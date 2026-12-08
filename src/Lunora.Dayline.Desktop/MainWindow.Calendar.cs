using System.Text.Json;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using Lunora.Dayline.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Windowing;
using WinRT.Interop;
using Windows.System;
using Windows.UI;
using Windows.Storage;

namespace Lunora_Dayline_Desktop;

public sealed partial class MainWindow : Window
{    private async Task RenderCalendarAsync()
    {
        var monthStart = new DateOnly(_calendarCursor.Year, _calendarCursor.Month, 1);
        var rangeStart = _calendarMode == "month"
            ? monthStart.AddDays(-(((int)monthStart.DayOfWeek + 6) % 7))
            : _calendarMode == "week"
                ? _calendarSelectedDate.AddDays(-(((int)_calendarSelectedDate.DayOfWeek + 6) % 7))
                : _calendarSelectedDate;
        var days = _calendarMode == "month" ? 42 : _calendarMode == "week" ? 7 : 1;
        var from = new DateTimeOffset(rangeStart.ToDateTime(TimeOnly.MinValue), TimeZoneInfo.Local.GetUtcOffset(rangeStart.ToDateTime(TimeOnly.MinValue)));
        var endDate = rangeStart.AddDays(days);
        var to = new DateTimeOffset(endDate.ToDateTime(TimeOnly.MinValue), TimeZoneInfo.Local.GetUtcOffset(endDate.ToDateTime(TimeOnly.MinValue)));
        var events = await _calendarStore.GetRangeAsync(from, to);
        CalendarMonthTitle.Text = _calendarMode == "day"
            ? _calendarSelectedDate.ToDateTime(TimeOnly.MinValue).ToString("d MMMM yyyy", CultureInfo.CurrentCulture)
            : _calendarMode == "week"
                ? $"{rangeStart:dd.MM} – {rangeStart.AddDays(6):dd.MM.yyyy}"
                : monthStart.ToDateTime(TimeOnly.MinValue).ToString("MMMM yyyy", CultureInfo.CurrentCulture);
        CalendarMonthGrid.Children.Clear();
        CalendarMonthGrid.RowDefinitions.Clear();
        CalendarMonthGrid.ColumnDefinitions.Clear();
        for (var col = 0; col < 7; col++) CalendarMonthGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var rows = _calendarMode == "month" ? 6 : _calendarMode == "week" ? 1 : 1;
        for (var row = 0; row < rows; row++) CalendarMonthGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(_calendarMode == "day" ? 220 : _calendarMode == "week" ? 148 : 112) });
        CalendarWeekdayHeader.Visibility = _calendarMode == "day" ? Visibility.Collapsed : Visibility.Visible;
        if (_calendarMode == "day")
        {
            CalendarMonthGrid.ColumnDefinitions.Clear();
            CalendarMonthGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }
        for (var i = 0; i < days; i++)
        {
            var date = rangeStart.AddDays(i);
            var dayEvents = events.Where(e => DateOnly.FromDateTime(e.StartsAt.ToLocalTime().DateTime) == date || (e.StartsAt.ToLocalTime().DateTime.Date < date.ToDateTime(TimeOnly.MinValue) && e.EndsAt.ToLocalTime().DateTime.Date > date.ToDateTime(TimeOnly.MinValue))).OrderBy(e => e.StartsAt).ToList();
            var content = new StackPanel { Spacing = 6, Padding = new Thickness(9) };
            var isToday = date == DateOnly.FromDateTime(DateTime.Today);
            var isSelected = date == _calendarSelectedDate;
            var number = new TextBlock
            {
                Text = date.Day.ToString(),
                FontSize = 16,
                FontWeight = isToday ? Microsoft.UI.Text.FontWeights.Bold : Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = (Brush)Application.Current.Resources[isSelected ? "AtlasAccentBrush" : "AtlasTextBrush"]
            };
            content.Children.Add(number);
            foreach (var ev in dayEvents.Take(_calendarMode == "month" ? 2 : 5))
            {
                content.Children.Add(new Border { Background = (Brush)Application.Current.Resources["AtlasAccentSoftBrush"], CornerRadius = new CornerRadius(6), Padding = new Thickness(6,3,6,3), Child = new TextBlock { Text = ev.IsAllDay ? ev.Title : ev.StartsAt.ToLocalTime().ToString("HH:mm") + "  " + ev.Title, Tag = "UserEventData", FontSize = 10, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = (Brush)Application.Current.Resources["AtlasTextBrush"], TextTrimming = TextTrimming.CharacterEllipsis } });
            }
            if (dayEvents.Count > (_calendarMode == "month" ? 2 : 5)) content.Children.Add(new TextBlock { Text = $"+{dayEvents.Count - (_calendarMode == "month" ? 2 : 5)} ещё", FontSize = 10, Foreground = (Brush)Application.Current.Resources["AtlasSecondaryBrush"] });
            var button = new Button
            {
                Content = content,
                Tag = date,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch,
                Padding = new Thickness(0),
                Background = (Brush)Application.Current.Resources[isSelected ? "AtlasSelectedBrush" : "AtlasSurfaceBrush"],
                BorderBrush = (Brush)Application.Current.Resources[isSelected || isToday ? "AtlasAccentBrush" : "AtlasBorderBrush"],
                BorderThickness = isSelected || isToday ? new Thickness(2) : new Thickness(1),
                CornerRadius = new CornerRadius(13),
                MinHeight = _calendarMode == "day" ? 220 : _calendarMode == "week" ? 148 : 112
            };
            button.Click += CalendarDate_Click;
            Grid.SetRow(button, _calendarMode == "month" ? i / 7 : 0);
            Grid.SetColumn(button, _calendarMode == "day" ? 0 : _calendarMode == "week" ? i : i % 7);
            CalendarMonthGrid.Children.Add(button);
        }
        CalendarSelectedDateTitle.Text = _calendarSelectedDate.ToDateTime(TimeOnly.MinValue).ToString("dddd, d MMMM", CultureInfo.CurrentCulture);
        _calendarSelectedEvents.Clear();
        foreach (var ev in events.Where(e => DateOnly.FromDateTime(e.StartsAt.ToLocalTime().DateTime) == _calendarSelectedDate || (e.StartsAt.ToLocalTime().DateTime.Date < _calendarSelectedDate.ToDateTime(TimeOnly.MinValue) && e.EndsAt.ToLocalTime().DateTime.Date > _calendarSelectedDate.ToDateTime(TimeOnly.MinValue))).OrderBy(e => e.StartsAt))
        {
            var time = ev.IsAllDay ? "Весь день" : ev.StartsAt.ToLocalTime().ToString("HH:mm") + "–" + ev.EndsAt.ToLocalTime().ToString("HH:mm");
            _calendarSelectedEvents.Add(new CalendarEventRow(ev.Id, time, ev.Title, ev.Category + (string.IsNullOrWhiteSpace(ev.Notes) ? "" : " · " + ev.Notes)));
        }
        CalendarSelectedDayEvents.ItemsSource = _calendarSelectedEvents;
        CalendarSelectedDayEmpty.Visibility = _calendarSelectedEvents.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        CalendarEventDate.Date = _calendarSelectedDate.ToDateTime(TimeOnly.MinValue);
        CalendarEventEndDate.Date = _calendarSelectedDate.ToDateTime(TimeOnly.MinValue);
        if (_languageInitialized) ApplyLanguageToVisualTree();
    }

    private async void CalendarDate_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: DateOnly date })
        {
            _calendarSelectedDate = date;
            if (_calendarMode == "month" && date.Month != _calendarCursor.Month) _calendarCursor = date;
            await RenderCalendarAsync();
        }
    }
    private async void CalendarPrevious_Click(object sender, RoutedEventArgs e)
    {
        if (_calendarMode == "day")
        {
            _calendarCursor = _calendarCursor.AddDays(-1);
            _calendarSelectedDate = _calendarCursor;
        }
        else if (_calendarMode == "week")
        {
            _calendarCursor = _calendarCursor.AddDays(-7);
            _calendarSelectedDate = _calendarCursor;
        }
        else
        {
            _calendarCursor = _calendarCursor.AddMonths(-1);
        }
        await RenderCalendarAsync();
    }
    private async void CalendarNext_Click(object sender, RoutedEventArgs e)
    {
        if (_calendarMode == "day")
        {
            _calendarCursor = _calendarCursor.AddDays(1);
            _calendarSelectedDate = _calendarCursor;
        }
        else if (_calendarMode == "week")
        {
            _calendarCursor = _calendarCursor.AddDays(7);
            _calendarSelectedDate = _calendarCursor;
        }
        else
        {
            _calendarCursor = _calendarCursor.AddMonths(1);
        }
        await RenderCalendarAsync();
    }
    private async void CalendarToday_Click(object sender, RoutedEventArgs e)
    {
        _calendarCursor = _calendarSelectedDate = DateOnly.FromDateTime(DateTime.Today); await RenderCalendarAsync();
    }
    private async void CalendarMode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is string mode)
        {
            _calendarMode = mode;
            CalendarMonthMode.Background = (Brush)Application.Current.Resources[mode == "month" ? "AtlasSelectedBrush" : "AtlasSurfaceBrush"];
            CalendarWeekMode.Background = (Brush)Application.Current.Resources[mode == "week" ? "AtlasSelectedBrush" : "AtlasSurfaceBrush"];
            CalendarDayMode.Background = (Brush)Application.Current.Resources[mode == "day" ? "AtlasSelectedBrush" : "AtlasSurfaceBrush"];
            await RenderCalendarAsync();
        }
    }
    private async Task LoadCalendarEventsAsync()
    {
        var from = DateTimeOffset.Now.Date;
        var items = await _calendarStore.GetRangeAsync(from, from.AddDays(400));
        _calendarEvents.Clear();
        foreach (var item in items)
        {
            var time = item.IsAllDay
                ? item.StartsAt.ToLocalTime().ToString("dd.MM.yyyy") + " · Весь день"
                : item.StartsAt.ToLocalTime().ToString("dd.MM HH:mm") + "–" + item.EndsAt.ToLocalTime().ToString("HH:mm");
            _calendarEvents.Add(new CalendarEventRow(item.Id, time, item.Title, item.Category + (string.IsNullOrWhiteSpace(item.Notes) ? "" : " · " + item.Notes)));
        }
        CalendarEventsEmpty.Visibility=_calendarEvents.Count==0?Visibility.Visible:Visibility.Collapsed; await RenderCalendarAsync();
    }
    private async void AddCalendarEvent_Click(object sender,RoutedEventArgs e)
    {
        var title=CalendarEventTitle.Text?.Trim();if(string.IsNullOrWhiteSpace(title)){CalendarEventStatus.Text=L("Добавь название события.");return;}
        var isAllDay = CalendarEventAllDay.IsOn;
        var sd = _calendarSelectedDate.ToDateTime(TimeOnly.MinValue);
        var ed = CalendarEventEndDate.Date.Date;
        var st = isAllDay ? sd : sd.Add(CalendarEventStart.Time);
        var et = isAllDay ? ed.AddDays(1) : ed.Add(CalendarEventEnd.Time);
        var start=new DateTimeOffset(st,TimeZoneInfo.Local.GetUtcOffset(st));var end=new DateTimeOffset(et,TimeZoneInfo.Local.GetUtcOffset(et));
        if(end<=start){CalendarEventStatus.Text=L("Окончание должно быть позже начала.");return;}
        var category=(CalendarEventCategory.SelectedItem as ComboBoxItem)?.Content?.ToString()??"Личное";
        await _calendarStore.CreateAsync(new CreateCalendarBlockRequest(title, start, end, category, IsAllDay: isAllDay));CalendarEventTitle.Text=""; CalendarEventAllDay.IsOn = false; CalendarEventStatus.Text="Событие сохранено."; if (!string.IsNullOrWhiteSpace(_oauthClientSettings.GoogleClientId)) { var pushed = await GoogleCalendarSync.ExportAtlasEventsAsync(_calendarStore, _oauthClientSettings.GoogleClientId, _oauthClientSettings.GoogleClientSecret); CalendarEventStatus.Text = pushed > 0 ? "Событие также отправлено в Google Calendar." : "Событие сохранено."; } await LoadCalendarEventsAsync();if(_hasBuiltPlan)await BuildPlanAsync();
    }
    private async void EditCalendarEvent_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: Guid id }) return;
        var item = await _calendarStore.GetByIdAsync(id);
        if (item is null) return;

        var title = new TextBox { Header = "Название", Text = item.Title };
        var startDate = new DatePicker { Header = "Дата начала", Date = item.StartsAt.LocalDateTime.Date, Language = "en-US" };
        var startTime = new TimePicker { Header = "Время начала", Time = item.StartsAt.LocalDateTime.TimeOfDay, ClockIdentifier = "24HourClock" };
        var endDate = new DatePicker { Header = "Дата окончания", Date = item.IsAllDay ? item.EndsAt.LocalDateTime.Date.AddDays(-1) : item.EndsAt.LocalDateTime.Date, Language = "en-US" };
        var endTime = new TimePicker { Header = "Время окончания", Time = item.EndsAt.LocalDateTime.TimeOfDay, ClockIdentifier = "24HourClock" };
        var allDay = new ToggleSwitch { Header = "Событие на весь день", IsOn = item.IsAllDay };
        var notes = new TextBox { Header = "Описание", Text = item.Notes ?? "", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 90 };
        var category = new ComboBox { Header = "Категория", MinWidth = 250 };
        foreach (var value in new[] { "Личное", "Работа", "Встреча", "Поездка", "Здоровье", "Другое", "Google Calendar" })
            category.Items.Add(new ComboBoxItem { Content = value });
        category.SelectedIndex = Math.Max(0, category.Items.Cast<ComboBoxItem>().ToList().FindIndex(x => x.Content?.ToString() == item.Category));
        var panel = new StackPanel { Spacing = 10, Children = { title, allDay, startDate, startTime, endDate, endTime, category, notes } };
        var dialog = new ContentDialog
        {
            Title = "Изменить событие",
            Content = panel,
            PrimaryButtonText = "Сохранить",
            CloseButtonText = "Отмена",
            XamlRoot = Content.XamlRoot
        };
        if (await ShowLocalizedDialogAsync(dialog) != ContentDialogResult.Primary) return;
        var isAllDay = allDay.IsOn;
        var startLocal = startDate.Date.Date + (isAllDay ? TimeSpan.Zero : startTime.Time);
        var endLocal = endDate.Date.Date + (isAllDay ? TimeSpan.FromDays(1) : endTime.Time);
        var start = new DateTimeOffset(startLocal, TimeZoneInfo.Local.GetUtcOffset(startLocal));
        var end = new DateTimeOffset(endLocal, TimeZoneInfo.Local.GetUtcOffset(endLocal));
        if (string.IsNullOrWhiteSpace(title.Text) || end <= start)
        {
            CalendarEventStatus.Text = "Проверь название и время события.";
            return;
        }
        var selectedCategory = (category.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? item.Category;
        var updated = await _calendarStore.UpdateAsync(id, new UpdateCalendarBlockRequest(title.Text, start, end, selectedCategory, notes.Text, isAllDay));
        if (updated is not null && !string.IsNullOrWhiteSpace(_oauthClientSettings.GoogleClientId))
        {
            try
            {
                if (updated.ExternalProvider == "Google" && !string.IsNullOrWhiteSpace(updated.ExternalId))
                    await GoogleCalendarSync.UpdateRemoteAsync(updated, _oauthClientSettings.GoogleClientId, _oauthClientSettings.GoogleClientSecret);
                else
                    await GoogleCalendarSync.ExportAtlasEventsAsync(_calendarStore, _oauthClientSettings.GoogleClientId, _oauthClientSettings.GoogleClientSecret);
                CalendarEventStatus.Text = "Событие обновлено и синхронизировано с Google Calendar.";
            }
            catch (Exception ex) { CalendarEventStatus.Text = "Событие сохранено локально. Ошибка Google: " + ex.Message; }
        }
        else CalendarEventStatus.Text = "Событие обновлено.";
        await LoadCalendarEventsAsync();
        if (_hasBuiltPlan) await BuildPlanAsync();
    }
    private async void DeleteCalendarEvent_Click(object sender,RoutedEventArgs e)
    {
        if(sender is not FrameworkElement{Tag:Guid id})return; var existing = await _calendarStore.GetByIdAsync(id); if (existing is not null && !string.IsNullOrWhiteSpace(_oauthClientSettings.GoogleClientId)) await GoogleCalendarSync.DeleteRemoteAsync(existing, _oauthClientSettings.GoogleClientId, _oauthClientSettings.GoogleClientSecret); await _calendarStore.DeleteAsync(id);await LoadCalendarEventsAsync();if(_hasBuiltPlan)await BuildPlanAsync();
    }

    private string CalendarOAuthSettingsPath => Path.Combine(Environment.GetEnvironmentVariable("LUNORA_DAYLINE_DATA_DIR") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lunora", "Dayline"), "calendar-oauth-settings.json");
    private OAuthClientSettings _oauthClientSettings = new();

    private async Task LoadOAuthClientSettingsAsync()
    {
        try
        {
                        _oauthClientSettings = new OAuthClientSettings(AppGoogleOAuthClientId, "", "");
            if (File.Exists(CalendarOAuthSettingsPath))
            {
                await using var stream = File.OpenRead(CalendarOAuthSettingsPath);
                var savedSettings = await JsonSerializer.DeserializeAsync<OAuthClientSettings>(stream) ?? new();
                _oauthClientSettings = savedSettings with { GoogleClientId = string.IsNullOrWhiteSpace(savedSettings.GoogleClientId) ? AppGoogleOAuthClientId : savedSettings.GoogleClientId };
            }

            // One-time migration: move any legacy plaintext secret into the current Windows user's DPAPI vault.
            if (!string.IsNullOrWhiteSpace(_oauthClientSettings.GoogleClientSecret))
                WindowsTokenVault.SaveGoogleClientSecret(_oauthClientSettings.GoogleClientSecret);

            var protectedSecret = WindowsTokenVault.LoadGoogleClientSecret();
            _oauthClientSettings = new OAuthClientSettings(_oauthClientSettings.GoogleClientId, _oauthClientSettings.MicrosoftClientId, protectedSecret);
            // Rewrite the settings file without the legacy plaintext secret after successful migration.
            if (File.Exists(CalendarOAuthSettingsPath) && !string.IsNullOrWhiteSpace(protectedSecret))
                await SaveOAuthClientSettingsAsync();
        }
        catch { }
    }

    private async Task SaveOAuthClientSettingsAsync()
    {
        var clientId = _oauthClientSettings.GoogleClientId.Trim();
        var clientSecret = WindowsTokenVault.LoadGoogleClientSecret();
        _oauthClientSettings = new OAuthClientSettings(clientId, "", clientSecret);

        Directory.CreateDirectory(Path.GetDirectoryName(CalendarOAuthSettingsPath)!);
        var temp = CalendarOAuthSettingsPath + ".tmp";
        var safeSettings = new OAuthClientSettings(clientId, "", "");
        try
        {
            await using (var stream = File.Create(temp))
                await JsonSerializer.SerializeAsync(stream, safeSettings, new JsonSerializerOptions { WriteIndented = true });
            File.Move(temp, CalendarOAuthSettingsPath, true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    private void StartCalendarAutoSync()
    {
        _calendarSyncTimer?.Stop();
        _calendarSyncTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(5) };
        _calendarSyncTimer.Tick += CalendarAutoSync_Tick;
        _calendarSyncTimer.Start();
    }

    private async void CalendarAutoSync_Tick(object? sender, object e)
    {
        if (_calendarSyncRunning || string.IsNullOrWhiteSpace(_oauthClientSettings.GoogleClientId)) return;
        _calendarSyncRunning = true;
        try
        {
            var sources = await _calendarSourceStore.GetAllAsync();
            var google = sources.FirstOrDefault(x => x.Provider == CalendarProviderKind.Google && x.IsEnabled && x.State == CalendarConnectionState.Connected);
            if (google is null) return;
            var result = await GoogleCalendarSync.SyncAsync(_calendarStore, _oauthClientSettings.GoogleClientId, _oauthClientSettings.GoogleClientSecret);
            await _calendarSourceStore.UpdateAsync(google.Id, new UpdateCalendarSourceRequest(LastSyncedAt: DateTimeOffset.Now, LastError: null));
            await LoadCalendarEventsAsync();
            if (_hasBuiltPlan) await BuildPlanAsync();
            CalendarSourcesStatus.Text = $"Автосинхронизация Google завершена. Импортировано/обновлено: {result.ImportedOrUpdated}; экспортировано: {result.Exported}.";
            if (_languageInitialized) ApplyLanguageToVisualTree();
        }
        catch (Exception ex)
        {
            CalendarSourcesStatus.Text = "Автосинхронизация Google: " + ex.Message;
            if (_languageInitialized) ApplyLanguageToVisualTree();
        }
        finally { _calendarSyncRunning = false; }
    }
    private async void SyncGoogleCalendar_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(_oauthClientSettings.GoogleClientId))
                throw new InvalidOperationException("В этой сборке ещё не настроено подключение Google Calendar.");
            CalendarSourcesStatus.Text = "Синхронизирую Google Calendar в обе стороны…";
            if (_languageInitialized) ApplyLanguageToVisualTree();
            var result = await GoogleCalendarSync.SyncAsync(_calendarStore, _oauthClientSettings.GoogleClientId, _oauthClientSettings.GoogleClientSecret);
            var source = (await _calendarSourceStore.GetAllAsync()).FirstOrDefault(x => x.Provider == CalendarProviderKind.Google);
            if (source is not null)
                await _calendarSourceStore.UpdateAsync(source.Id, new UpdateCalendarSourceRequest(Direction: CalendarSyncDirection.Bidirectional, LastSyncedAt: DateTimeOffset.Now, LastError: null, State: CalendarConnectionState.Connected));
            await LoadCalendarEventsAsync();
            await LoadCalendarSourcesAsync();
            if (_hasBuiltPlan) await BuildPlanAsync();
            CalendarSourcesStatus.Text = $"Двусторонняя синхронизация завершена. Импортировано/обновлено: {result.ImportedOrUpdated}; экспортировано: {result.Exported}; пропущено: {result.Skipped}.";
            if (_languageInitialized) ApplyLanguageToVisualTree();
        }
        catch (Exception ex) { CalendarSourcesStatus.Text = "Ошибка синхронизации Google Calendar: " + ex.Message; }
    }
    private async void ConnectGoogleCalendar_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_oauthClientSettings.GoogleClientId))
        {
            CalendarSourcesStatus.Text = "Подключение Google Calendar ещё не настроено в этой сборке Lunora.";
            if (_languageInitialized) ApplyLanguageToVisualTree();
            if (_languageInitialized) ApplyLanguageToVisualTree();
            return;
        }
        await ConnectCalendarProviderAsync("Google", _oauthClientSettings.GoogleClientId, _oauthClientSettings.GoogleClientSecret);
    }

    private async Task ConnectCalendarProviderAsync(string provider, string clientId, string? clientSecret = null)
    {
        CalendarSourcesStatus.Text = $"Открываю авторизацию {provider} в браузере…";
        if (_languageInitialized) ApplyLanguageToVisualTree();
        try
        {
            await SaveOAuthClientSettingsAsync();
            if (provider.Equals("Google", StringComparison.OrdinalIgnoreCase))
                clientSecret = WindowsTokenVault.LoadGoogleClientSecret();
            var result = await CalendarOAuthClient.ConnectAsync(provider, clientId, clientSecret);
            var sources = await _calendarSourceStore.GetAllAsync();
            var source = sources.FirstOrDefault(x => x.Provider.ToString() == provider);
            if (source is null)
                source = await _calendarSourceStore.CreateAsync(new CreateCalendarSourceRequest(Enum.Parse<CalendarProviderKind>(provider), AccountLabel: result.AccountLabel));
            await _calendarSourceStore.UpdateAsync(source.Id, new UpdateCalendarSourceRequest(
                AccountLabel: result.AccountLabel,
                State: CalendarConnectionState.Connected,
                LastSyncedAt: null,
                LastError: null));
            if (provider.Equals("Google", StringComparison.OrdinalIgnoreCase))
            {
                CalendarSourcesStatus.Text = "Google подключён. Загружаю события календаря…";
                if (_languageInitialized) ApplyLanguageToVisualTree();
                var imported = await GoogleCalendarSync.SyncAsync(_calendarStore, clientId, clientSecret);
                await _calendarSourceStore.UpdateAsync(source.Id, new UpdateCalendarSourceRequest(LastSyncedAt: DateTimeOffset.Now, LastError: null));
                await LoadCalendarEventsAsync();
                if (_hasBuiltPlan) await BuildPlanAsync();
                CalendarSourcesStatus.Text = $"Google Calendar синхронизирован в обе стороны. Импортировано/обновлено: {imported.ImportedOrUpdated}; экспортировано: {imported.Exported}; пропущено: {imported.Skipped}.";
                if (_languageInitialized) ApplyLanguageToVisualTree();
            }            await LoadCalendarSourcesAsync();
        }
        catch (Exception ex)
        {
            if (provider.Equals("Google", StringComparison.OrdinalIgnoreCase))
            {
                var sources = await _calendarSourceStore.GetAllAsync();
                var source = sources.FirstOrDefault(x => x.Provider.ToString() == provider);
                if (source is not null)
                    await _calendarSourceStore.UpdateAsync(source.Id, new UpdateCalendarSourceRequest(State: CalendarConnectionState.Disconnected, LastError: ex.Message, ClearSyncMetadata: true));
                await LoadCalendarSourcesAsync();
            }
            CalendarSourcesStatus.Text = $"Не удалось подключить или синхронизировать {provider}: {ex.Message}";
            if (_languageInitialized) ApplyLanguageToVisualTree();
        }
    }
    private readonly CalendarSourceStore _calendarSourceStore = new();
    private sealed record CalendarSourceRow(Guid Id, string Name, string Color, string StatusLabel, string DirectionLabel);
    private readonly ObservableCollection<CalendarSourceRow> _calendarSourceRows = [];

    private async Task LoadCalendarSourcesAsync()
    {
        await _calendarSourceStore.EnsureLocalAsync();
        var sources = await _calendarSourceStore.GetAllAsync();
        _calendarSourceRows.Clear();
        foreach (var source in sources)
        {
            var status = source.State switch
            {
                CalendarConnectionState.Local => "Локальный источник · всегда доступен",
                CalendarConnectionState.NotConfigured => "Ожидает настройки OAuth",
                CalendarConnectionState.Disconnected => "Не подключён",
                CalendarConnectionState.Connected => source.LastSyncedAt is null ? "Подключён" : "Синхронизирован " + source.LastSyncedAt.Value.ToLocalTime().ToString("dd.MM HH:mm"),
                CalendarConnectionState.NeedsAttention => "Требуется разрешение Windows",
                _ => "Требует внимания"
            };
            var direction = source.Direction switch
            {
                CalendarSyncDirection.ImportOnly => "Только импорт",
                CalendarSyncDirection.ExportOnly => "Только экспорт",
                _ => "Двусторонний"
            };
            _calendarSourceRows.Add(new CalendarSourceRow(source.Id, source.Name, source.Color, status, direction));
        }
        CalendarSourcesList.ItemsSource = _calendarSourceRows;
        if (_languageInitialized) ApplyLanguageToVisualTree();
    }

    private async void AddCalendarSource_Click(object sender, RoutedEventArgs e)
    {
        if (CalendarProviderPicker.SelectedItem is not ComboBoxItem selected || selected.Tag is not string providerName ||
            !Enum.TryParse<CalendarProviderKind>(providerName, out var provider)) return;
        try
        {
            var addedSource = await _calendarSourceStore.CreateAsync(new CreateCalendarSourceRequest(provider));
            if (provider == CalendarProviderKind.LunoraAtelier)
                await _calendarSourceStore.UpdateAsync(addedSource.Id, new UpdateCalendarSourceRequest(State: CalendarConnectionState.Connected, LastError: null));
            await LoadCalendarSourcesAsync();
            CalendarSourcesStatus.Text = provider switch
            {
                CalendarProviderKind.Google => "Источник Google добавлен. Следующий этап: OAuth-подключение к Google Calendar API.",
                CalendarProviderKind.LunoraAtelier => "Lunora Atelier подключён к общему календарю Atlas. События будут отображаться в календаре панели задач Atelier.",
                _ => "Источник добавлен."
            };
        }
        catch (Exception ex) { CalendarSourcesStatus.Text = "Не удалось добавить источник: " + ex.Message; }
    }

}