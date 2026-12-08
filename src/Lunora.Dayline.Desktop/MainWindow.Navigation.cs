using System.Text.Json;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Diagnostics;
using Microsoft.Windows.Storage.Pickers;
using Lunora.Dayline.Core;
using TaskState = Lunora.Dayline.Core.TaskStatus;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Path = System.IO.Path;
using Microsoft.UI.Windowing;
using WinRT.Interop;
using Windows.System;
using Windows.UI;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Lunora_Dayline_Desktop;

public sealed partial class MainWindow : Window
{
    private async Task InitializeAsync()
    {
        var today = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd");
        try
        {
            if (File.Exists(PlanOrderPath))
            {
                await using var stream = File.OpenRead(PlanOrderPath);
                var saved = await JsonSerializer.DeserializeAsync<Dictionary<string, List<Guid>>>(stream);
                _hasBuiltPlan = saved?.ContainsKey(today) == true;
            }
        }
        catch { _hasBuiltPlan = false; }

        await LoadAppearanceSettingsAsync();
        await InitializeLanguageAsync();
        await LoadPlannerSettingsAsync();
        await LoadCalendarSourcesAsync();
        await LoadOAuthClientSettingsAsync();
        await LoadBackupSummaryAsync();
        StartCalendarAutoSync();
        await RefreshAsync();
        if (_currentView == "today" && _hasBuiltPlan && _planRows.Count == 0)
            await BuildPlanAsync();
    }
    private void ApplyTitleBarTheme(Windows.UI.Color? backgroundOverride = null, Windows.UI.Color? accentOverride = null, Windows.UI.Color? textOverride = null)

    {

        var hwnd = WindowNative.GetWindowHandle(this);

        var windowId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwnd);

        var appWindow = AppWindow.GetFromWindowId(windowId);

        appWindow.Title = string.Empty;
        this.Title = string.Empty;
        var titleBar = appWindow.TitleBar;
        titleBar.ExtendsContentIntoTitleBar = true;
        titleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        var titleBackground = backgroundOverride ?? ThemeColorFromArgb(255, 12, 20, 29);
        var titleAccent = accentOverride ?? ThemeColorFromArgb(255, 49, 83, 107);
        var titleText = textOverride ?? ThemeColorFromArgb(255, 240, 245, 248);
        titleBar.BackgroundColor = titleBackground;

        titleBar.ForegroundColor = titleText;

        // In extended-titlebar mode caption buttons must be transparent so the custom titlebar surface continues behind them.
        var transparentCaption = Windows.UI.Color.FromArgb(0, 0, 0, 0);
        titleBar.ButtonBackgroundColor = transparentCaption;

        titleBar.ButtonForegroundColor = titleText;

        titleBar.ButtonHoverBackgroundColor = titleAccent;

        titleBar.ButtonHoverForegroundColor = ThemeColorFromArgb(255, 255, 255, 255);

        titleBar.ButtonPressedBackgroundColor = titleAccent;

        titleBar.ButtonPressedForegroundColor = ThemeColorFromArgb(255, 255, 255, 255);

        titleBar.ButtonInactiveBackgroundColor = transparentCaption;

        titleBar.ButtonInactiveForegroundColor = ThemeColorFromArgb(255, 125, 144, 158);

    }



    private void MainScroll_SizeChanged(object sender, SizeChangedEventArgs e)

    {

        if (MainScroll.ActualWidth > 0)

            PageContent.Width = Math.Max(720, MainScroll.ActualWidth - 84);

    }



    private void SetActiveNavigation()
    {
        var buttons = new Dictionary<string, Button>
        {
            ["today"] = TodayNavButton,
            ["atlas"] = AtlasNavButton,
            ["inbox"] = InboxNavButton,
            ["planned"] = PlannedNavButton,
            ["projects"] = ProjectsNavButton,
            ["calendar"] = CalendarNavButton,
            ["completed"] = CompletedNavButton,
            ["settings"] = SettingsNavButton
        };

        MainScroll.Visibility = _currentView == "atlas" ? Visibility.Collapsed : Visibility.Visible;
        AtlasPage.Visibility = _currentView == "atlas" ? Visibility.Visible : Visibility.Collapsed;
        var palette = CurrentPalette;
        var transparent = new SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0));
        foreach (var button in buttons.Values)
        {
            button.Background = transparent;
            button.BorderBrush = transparent;
            button.BorderThickness = new Thickness(1);
            button.Foreground = new SolidColorBrush(ParseAppearanceColor(palette.Secondary));
        }

        if (buttons.TryGetValue(_currentView, out var active))
        {
            active.Background = (Brush)Application.Current.Resources["AtlasSelectedBrush"];
            active.BorderBrush = (Brush)Application.Current.Resources["AtlasBorderBrush"];
            active.Foreground = new SolidColorBrush(ParseAppearanceColor(palette.Text));
        }
    }

    private async Task RefreshAsync()

    {

        var all = await _store.GetAllAsync();

        var active = all.Where(x => x.Status is not TaskState.Completed and not TaskState.Cancelled);

        IEnumerable<DaylineTask> visible = _currentView switch

        {

            "inbox" => active.Where(x => x.Status == TaskState.Inbox).OrderByDescending(x => x.CreatedAt),
            "planned" => active.Where(x => x.Status == TaskState.Planned).OrderBy(x => x.DueAt).ThenByDescending(x => x.Priority),

            "projects" => active.Where(x => !string.IsNullOrWhiteSpace(x.Project)).OrderBy(x => x.Project).ThenByDescending(x => x.Priority),

            "calendar" => active.Where(x => x.DueAt is not null).OrderBy(x => x.DueAt),

            "completed" => all.Where(x => x.Status == TaskState.Completed).OrderByDescending(x => x.UpdatedAt),

            "settings" => [],

            _ => active.Where(x => x.DueAt is null || DateOnly.FromDateTime(x.DueAt.Value.LocalDateTime) <= DateOnly.FromDateTime(DateTime.Today))

                .OrderByDescending(x => x.Priority).ThenBy(x => x.DueAt)

        };



        _tasks.Clear();

        foreach (var task in visible) _tasks.Add(task);



        var completedTasks = all.Where(x => x.Status == TaskState.Completed).ToList();
        var weekStart = DateTime.Today.AddDays(-(((int)DateTime.Today.DayOfWeek + 6) % 7));
        CompletedHistoryTotal.Text = completedTasks.Count.ToString();
        CompletedHistoryWeek.Text = completedTasks.Count(x => x.UpdatedAt.LocalDateTime.Date >= weekStart && x.UpdatedAt.LocalDateTime.Date <= DateTime.Today).ToString();
        CompletedHistoryProjects.Text = completedTasks.Where(x => !string.IsNullOrWhiteSpace(x.Project)).Select(x => x.Project).Distinct(StringComparer.OrdinalIgnoreCase).Count().ToString();
        var completedTotal = all.Count(x => x.Status == TaskState.Completed);

        CompletedCount.Text = completedTotal.ToString();

        TaskCount.Text = FormatTaskCount(_tasks.Count);
        if (_currentView == "inbox")
        {
            var inboxTasks = _tasks.ToList();
            InboxTotalCount.Text = FormatTaskCount(inboxTasks.Count);
            InboxPriorityCount.Text = inboxTasks.Count(x => x.Priority >= TaskPriority.High).ToString();
            InboxOverdueCount.Text = inboxTasks.Count(x => x.DueAt is not null && x.DueAt.Value.LocalDateTime.Date < DateTime.Today).ToString();
        }

        ListStateBadgeText.Text = _currentView switch
        {
            "inbox" => L("ВХОДЯЩИЕ · ") + _tasks.Count,
            "planned" => L("ЗАПЛАНИРОВАНО · ") + _tasks.Count,
            "completed" => L("ЗАВЕРШЕНО · ") + _tasks.Count,
            "projects" => "ПРОЕКТЫ",
            "calendar" => "ПО ДАТАМ",
            "settings" => "НАСТРОЙКИ",
            _ => "СЕГОДНЯ"
        };

        if (_currentView == "inbox")
        {
            EmptyStateTitle.Text = L("Входящие разобраны");
            EmptyStateSubtitle.Text = L("Новых задач нет. Можно спокойно заняться текущими проектами.");
        }
        else if (_currentView == "planned")
        {
            EmptyStateTitle.Text = L("Пока ничего не запланировано");
            EmptyStateSubtitle.Text = L("Задачи со статусом «Запланировано» будут собраны здесь.");
        }
        else
        {
            EmptyStateTitle.Text = "Пока здесь тихо";
            EmptyStateSubtitle.Text = "Добавь первую задачу выше. Остальное постепенно организуем.";
        }

        var isSettings = _currentView == "settings";

        var isProjects = _currentView == "projects";

        ProjectsPanel.Visibility = isProjects ? Visibility.Visible : Visibility.Collapsed;
        CalendarEventsPanel.Visibility = _currentView == "calendar" ? Visibility.Visible : Visibility.Collapsed;

        PlannerPanel.Visibility = _currentView == "today" ? Visibility.Visible : Visibility.Collapsed;
        AtlasShortcutPanel.Visibility = _currentView == "today" ? Visibility.Visible : Visibility.Collapsed;
        OverviewCards.Visibility = _currentView == "today" ? Visibility.Visible : Visibility.Collapsed;


        InboxSummaryPanel.Visibility = _currentView == "inbox" ? Visibility.Visible : Visibility.Collapsed;
        CompletedSummaryPanel.Visibility = _currentView == "completed" ? Visibility.Visible : Visibility.Collapsed;
        if (_currentView == "inbox")
        {
            DateLabel.Text = "РАЗБОР  /  ВХОДЯЩИЕ";
            GreetingTitle.Text = "Сначала разберём главное.";
            GreetingSubtitle.Text = "Собери новые задачи в понятный план и реши, что делать дальше.";
            ListTitle.Text = "Очередь разбора";
            ListSubtitle.Text = "Назначай приоритеты, сроки и проекты. Всё неразобранное собрано здесь.";
            CaptureHeading.Visibility = Visibility.Visible;
            CapturePanel.Visibility = Visibility.Visible;
        }

        CaptureHeading.Visibility = isSettings || isProjects || _currentView == "completed" ? Visibility.Collapsed : Visibility.Visible;

        CapturePanel.Visibility = isSettings || isProjects || _currentView == "completed" ? Visibility.Collapsed : Visibility.Visible;

        TasksSection.Visibility = isSettings || isProjects || _currentView == "calendar" ? Visibility.Collapsed : Visibility.Visible;

        SettingsPanel.Visibility = isSettings ? Visibility.Visible : Visibility.Collapsed;
        // Restore full-width composition for non-dashboard sections.
        ProjectsPanel.SetValue(Grid.ColumnSpanProperty, 2);
        CalendarEventsPanel.SetValue(Grid.ColumnSpanProperty, 2);
        SettingsPanel.SetValue(Grid.ColumnSpanProperty, 2);
        var fullWidthTaskView = _currentView is "inbox" or "planned" or "completed";
        CapturePanel.SetValue(Grid.ColumnSpanProperty, _currentView is "inbox" or "planned" ? 2 : 1);
        TasksSection.SetValue(Grid.ColumnSpanProperty, fullWidthTaskView ? 2 : 1);
        TasksSection.SetValue(Grid.ColumnProperty, fullWidthTaskView ? 0 : 1);

        EmptyState.Visibility = isSettings || _tasks.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        if (_currentView == "completed") { EmptyStateTitle.Text = L("История пока пуста"); EmptyStateSubtitle.Text = L("Завершённые задачи появятся здесь. Их можно вернуть в работу."); }



        if (_currentView == "calendar") await LoadCalendarEventsAsync();

        if (_currentView == "completed")

        {

            FocusCount.Text = _tasks.Count + " " + L("завершено");

            FocusDescription.Text = "Здесь можно просматривать, редактировать, удалять и возвращать задачи в работу.";

        }

        else if (_currentView == "projects")

        {

            FocusCount.Text = $"{_projects.Count} проектов";

            FocusDescription.Text = "Проектные пространства, материалы и референсы в одной библиотеке.";

        }

        else if (_currentView == "settings")

        {

            FocusCount.Text = "Всё под контролем";

            FocusDescription.Text = "Dayline хранит задачи локально на этом компьютере. Синхронизация и внешние действия пока не подключены.";

        }

        else

        {

            if (_currentView == "today" && _hasBuiltPlan) await BuildPlanAsync();

            FocusCount.Text = _tasks.Count == 0 ? L("Начнём спокойно") : $"{FormatTaskCount(_tasks.Count)} {L("в списке")}";

            FocusDescription.Text = _tasks.Count == 0

                ? "Добавь дела, а я помогу навести порядок."

                : $"{L("Примерная нагрузка:")} {_tasks.Sum(x => x.EstimateMinutes ?? 0)}{(_uiLanguage == "en" ? " min." : " мин.")} {L("Можно идти по порядку.")}";

        }

        var selectedTheme = (AppearanceThemePicker.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "moonlight";
        var selectedMode = GetEffectiveAppearanceMode();
        var activePalette = selectedMode == "light" ? AppearancePalettes[selectedTheme].Light : AppearancePalettes[selectedTheme].Dark;
        if (_languageInitialized) ApplyLanguageToVisualTree();

    }



    private async void NavigateAtlas_Click(object sender, RoutedEventArgs e)
    {
        _currentView = "atlas";
        WorkspaceLabel.Text = "Атлас";
        SetActiveNavigation();
        await LoadAtlasProjectSelectorAsync();
        DaylineCommandInput.Focus(FocusState.Programmatic);
    }

    private async Task LoadAtlasProjectSelectorAsync()
    {
        var projects = await _projectStore.GetAllAsync();
        var previous = _atlasSelectedProjectId;
        AtlasProjectSelector.SelectionChanged -= AtlasProjectSelector_SelectionChanged;
        AtlasProjectSelector.Items.Clear();
        AtlasProjectSelector.Items.Add(new ComboBoxItem { Content = "Все проекты", Tag = "" });
        foreach (var project in projects.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase))
            AtlasProjectSelector.Items.Add(new ComboBoxItem { Content = project.Name, Tag = project.Id.ToString() });
        var selectedIndex = 0;
        if (previous is Guid selected)
            for (var i = 1; i < AtlasProjectSelector.Items.Count; i++)
                if (AtlasProjectSelector.Items[i] is ComboBoxItem item && string.Equals(item.Tag?.ToString(), selected.ToString(), StringComparison.OrdinalIgnoreCase)) { selectedIndex = i; break; }
        AtlasProjectSelector.SelectedIndex = selectedIndex;
        if (_languageInitialized) ApplyLanguageToVisualTree();
        _atlasSelectedProjectId = selectedIndex > 0 && AtlasProjectSelector.Items[selectedIndex] is ComboBoxItem selectedItem && Guid.TryParse(selectedItem.Tag?.ToString(), out var id) ? id : null;
        AtlasProjectSelector.SelectionChanged += AtlasProjectSelector_SelectionChanged;
        AssistantProviderStatus.Text = _atlasSelectedProjectId is Guid ? "Контекст выбранного проекта загружен." : "Контекст: все проекты и задачи.";
        if (_languageInitialized) ApplyLanguageToVisualTree();
        await RefreshAtlasConversationListAsync();
        var active = _activeAtlasConversationId is Guid activeId ? await _atlasConversationStore.GetAsync(activeId) : null;
        if (active is null || active.ProjectId != _atlasSelectedProjectId)
        {
            var matching = (await _atlasConversationStore.GetAllAsync()).FirstOrDefault(x => x.ProjectId == _atlasSelectedProjectId);
            if (matching is null) await CreateAtlasConversationAsync(); else await OpenAtlasConversationAsync(matching.Id);
        }
        else await OpenAtlasConversationAsync(active.Id);    }

    private async void AtlasProjectSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AtlasProjectSelector.SelectedItem is not ComboBoxItem item) return;
        ClearAtlasAnalysisPanels();
        _atlasSelectedProjectId = Guid.TryParse(item.Tag?.ToString(), out var id) ? id : null;
        AssistantProviderStatus.Text = _atlasSelectedProjectId is Guid ? $"Контекст проекта: {item.Content}. Новые запросы будут ограничены этим проектом." : "Контекст: все проекты и задачи.";
        await RefreshAtlasConversationListAsync();
        var active = _activeAtlasConversationId is Guid activeId ? await _atlasConversationStore.GetAsync(activeId) : null;
        if (active is null || active.ProjectId != _atlasSelectedProjectId)
        {
            var matching = (await _atlasConversationStore.GetAllAsync()).FirstOrDefault(x => x.ProjectId == _atlasSelectedProjectId);
            if (matching is null) await CreateAtlasConversationAsync();
            else await OpenAtlasConversationAsync(matching.Id);
        }
        else await OpenAtlasConversationAsync(active.Id);
    }

    private async void NavigateToday_Click(object sender, RoutedEventArgs e)

    {

        _currentView = "today";

        WorkspaceLabel.Text = "Твоё пространство";

        GreetingTitle.Text = "Твой день. Твой ритм.";

        GreetingSubtitle.Text = "Всё важное в одном месте. Остальное можно отпустить.";

        ListTitle.Text = "Ближайшие дела";

        ListSubtitle.Text = "Твой список на сегодня";

        SetActiveNavigation();

        await LoadCalendarSourcesAsync();
        await LoadOAuthClientSettingsAsync();
        await LoadBackupSummaryAsync();
        await RefreshAsync();

    }



    private async void NavigateInbox_Click(object sender, RoutedEventArgs e)

    {

        _currentView = "inbox";

        WorkspaceLabel.Text = "Входящие";

        DateLabel.Text = "РАБОЧЕЕ ПРОСТРАНСТВО  /  ВХОДЯЩИЕ";
        GreetingTitle.Text = "Сначала разберём главное.";

        GreetingSubtitle.Text = "Собери новые задачи в понятный план и реши, что делать дальше.";

        ListTitle.Text = "Неразобранные задачи";

        ListSubtitle.Text = "Разбери новые задачи, назначь приоритеты и сроки.";

        SetActiveNavigation();

        await LoadCalendarSourcesAsync();
        await LoadOAuthClientSettingsAsync();
        await LoadBackupSummaryAsync();
        await RefreshAsync();

    }



    private async void NavigatePlanned_Click(object sender, RoutedEventArgs e)
    {
        _currentView = "planned";
        WorkspaceLabel.Text = "Запланировано";
        DateLabel.Text = "РАБОЧЕЕ ПРОСТРАНСТВО  /  ПЛАНЫ";
        GreetingTitle.Text = "Всё, чему уже нашлось место.";
        GreetingSubtitle.Text = "Задачи, которые ты решила запланировать, собраны отдельно от новых входящих.";
        ListTitle.Text = "Запланированные задачи";
        ListSubtitle.Text = "Сроки, приоритеты и дальнейшие действия.";
        SetActiveNavigation();
        await RefreshAsync();
    }


    private async void NavigateProjects_Click(object sender, RoutedEventArgs e)

    {

        _currentView = "projects";

        WorkspaceLabel.Text = "Проекты";

        DateLabel.Text = "РАБОЧЕЕ ПРОСТРАНСТВО  /  ПРОЕКТЫ";
        GreetingTitle.Text = "Всё начинается с идеи.";

        GreetingSubtitle.Text = "Структура, ход работы, визуальные карты и материалы каждого проекта.";

        ListTitle.Text = "Твои рабочие пространства";

        ListSubtitle.Text = "Управляй проектами, собирай материалы и храни референсы в одном месте.";

        SetActiveNavigation();

        await RefreshAsync();

        await LoadProjectsAsync();
        if (_languageInitialized) ApplyLanguageToVisualTree();

    }



    private async void NavigateCalendar_Click(object sender, RoutedEventArgs e)

    {

        _currentView = "calendar";

        WorkspaceLabel.Text = "Календарь";

        GreetingTitle.Text = "Время тоже ресурс.";

        GreetingSubtitle.Text = "События, встречи и сроки собраны в одном календаре. Занятость учитывается при составлении плана.";

        ListTitle.Text = "Запланированные по дате";

        ListSubtitle.Text = "Управляй событиями и смотри, чем занято твоё время.";

        SetActiveNavigation();

        await LoadCalendarSourcesAsync();
        await LoadOAuthClientSettingsAsync();
        await LoadBackupSummaryAsync();
        await RefreshAsync();

    }



    private async void NavigateCompleted_Click(object sender, RoutedEventArgs e)

    {

        _currentView = "completed";

        WorkspaceLabel.Text = "Выполненные";

        GreetingTitle.Text = "Сделано. И не потеряно.";

        GreetingSubtitle.Text = "Все завершённые задачи остаются здесь, пока ты сама не решишь их удалить.";

        ListTitle.Text = "История выполненных задач";

        ListSubtitle.Text = "Можно изменить задачу или вернуть её в активную работу";

        SetActiveNavigation();

        await LoadCalendarSourcesAsync();
        await LoadOAuthClientSettingsAsync();
        await LoadBackupSummaryAsync();
        await RefreshAsync();

    }



    private async void NavigateSettings_Click(object sender, RoutedEventArgs e)

    {

        _currentView = "settings";

        WorkspaceLabel.Text = "Настройки";

        GreetingTitle.Text = "Твоё пространство. Твои правила.";

        GreetingSubtitle.Text = "Основные сведения о приложении и хранении данных.";

        ListTitle.Text = "Локальное хранение";

        ListSubtitle.Text = "Настройки и подключённые возможности";

        SetActiveNavigation();

        await LoadCalendarSourcesAsync();
        await LoadOAuthClientSettingsAsync();
        await LoadBackupSummaryAsync();
        await RefreshAsync();

    }




}
