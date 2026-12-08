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
    private async Task LoadProjectsAsync(Guid? selectId = null)

    {

        var items = await _projectStore.GetAllAsync();

        var tasks = await _store.GetAllAsync();

        var knownNames = items.Select(x => x.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var legacyName in tasks.Select(x => x.Project).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase))

        {

            if (legacyName is null || knownNames.Contains(legacyName)) continue;

            await _projectStore.CreateAsync(new CreateProjectRequest(legacyName, "Проект импортирован из существующих задач"));

            knownNames.Add(legacyName);

        }

        items = await _projectStore.GetAllAsync();

        _projects.Clear();

        foreach (var item in items.OrderByDescending(x => x.UpdatedAt))
            _projects.Add(item);

        ProjectsEmptyLabel.Visibility = _projects.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        FocusCount.Text = $"{_projects.Count} проектов";

        FocusDescription.Text = "Проектные пространства, материалы и референсы в одной библиотеке.";

        var target = selectId is null ? _selectedProject?.Id : selectId.Value;

        var selected = target is null ? null : _projects.FirstOrDefault(x => x.Id == target.Value);

        if (selected is null && _projects.Count > 0) selected = _projects[0];

        ProjectsList.SelectedItem = selected;

        if (selected is null)

        {

            _selectedProject = null;

            SelectedProjectName.Text = "Выбери проект";

            SelectedProjectDescription.Text = "Создай проект, чтобы собрать его структуру, материалы и референсы.";

            _references.Clear();

            ProjectCanvas.Children.Clear();

            CanvasSummary.Text = "Выбери проект, чтобы открыть его полотно.";

            UpdateReferenceEmptyState();

        }

        else

        {

            _selectedProject = selected;

            await LoadReferencesAsync(selected.Id);

            await LoadCanvasAsync(selected.Id);
            await RefreshProjectWorkspaceAsync();
            if (_languageInitialized) ApplyLanguageToVisualTree();

        }

    }



    private async void ProjectsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ProjectsList.SelectedItem is not AtlasProject project) return;
        if (_selectedProject?.Id == project.Id) return;

        _selectedProject = project;
        await LoadReferencesAsync(project.Id);
        await LoadCanvasAsync(project.Id);
        await RefreshProjectWorkspaceAsync();
    }



    private sealed record ReferenceRow(Guid Id, string FileName, string Category, string? Notes, ImageSource? Thumbnail, string FileTypeLabel);
    private sealed record ProjectListRow(AtlasProject Project, ImageSource? Preview);



    private async Task LoadReferencesAsync(Guid projectId)

    {

        var project = _projects.FirstOrDefault(x => x.Id == projectId);

        if (project is null) return;

        SelectedProjectName.Text = project.Name;

        var projectTaskCount = (await _store.GetAllAsync()).Count(x => string.Equals(x.Project, project.Name, StringComparison.OrdinalIgnoreCase));

        var description = string.IsNullOrWhiteSpace(project.Description)

            ? "Добавь описание проекта, а затем прикрепи материалы и референсы."

            : project.Description;

        SelectedProjectDescription.Text = $"{description} · {projectTaskCount} задач";

        var items = await _referenceStore.GetForProjectAsync(projectId);

        _references.Clear();

        foreach (var item in items.OrderByDescending(x => x.AddedAt))

        {

            ImageSource? thumbnail = null;

            var extension = item.Extension.ToLowerInvariant();

            if (extension is ".png" or ".jpg" or ".jpeg" or ".webp" or ".bmp" or ".gif" or ".svg")

            {

                var storedPath = _referenceStore.GetStoredPath(item);

                if (File.Exists(storedPath))

                    thumbnail = extension == ".svg" ? new SvgImageSource(new Uri(storedPath)) : new BitmapImage(new Uri(storedPath));

            }

            var typeLabel = extension.TrimStart('.').ToUpperInvariant();
            _references.Add(new ReferenceRow(item.Id, item.FileName, item.Category, item.Notes, thumbnail, typeLabel));
        }

        ReferenceSummary.Text = $"{_references.Count} материалов · файлы хранятся локально в библиотеке Atlas";

        UpdateReferenceEmptyState();

    }



    private void UpdateReferenceEmptyState()

    {

        ReferencesEmptyLabel.Visibility = _references.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        ProjectReferencesList.Visibility = _references.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

    }





    private async void EditTaskDependencies_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not Guid taskId || _selectedProject is null) return;
        var allTasks = (await _store.GetAllAsync()).Where(x => string.Equals(x.Project, _selectedProject.Name, StringComparison.OrdinalIgnoreCase)
            && x.Status != TaskState.Cancelled).OrderBy(x => x.Title).ToList();
        var task = allTasks.FirstOrDefault(x => x.Id == taskId);
        if (task is null) return;
        var current = (await _taskDependencyStore.GetAllAsync()).Where(x => x.ProjectTaskId == taskId)
            .Select(x => x.PrerequisiteTaskId).ToHashSet();
        var choices = allTasks.Where(x => x.Id != taskId).ToList();
        var list = new ListView
        {
            SelectionMode = ListViewSelectionMode.Multiple,
            MaxHeight = 320,
            ItemsSource = choices,
            DisplayMemberPath = "Title"
        };
        foreach (var choice in choices)
            if (current.Contains(choice.Id)) list.SelectedItems.Add(choice);
        var content = new StackPanel { Spacing = 8 };
        content.Children.Add(new TextBlock { Text = $"Отметь задачи, которые должны быть выполнены до «{task.Title}».", TextWrapping = TextWrapping.Wrap });
        content.Children.Add(list);
        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = "Зависимости задачи",
            Content = content,
            PrimaryButtonText = "Сохранить",
            CloseButtonText = "Отмена",
            DefaultButton = ContentDialogButton.Primary
        };
        if (await ShowLocalizedDialogAsync(dialog) != ContentDialogResult.Primary) return;
        var selected = list.SelectedItems.OfType<DaylineTask>().Select(x => x.Id).ToArray();
        try
        {
            await _taskDependencyStore.SetPrerequisitesAsync(taskId, selected, allTasks);
            await RefreshProjectWorkspaceAsync();
            await LoadCanvasAsync(_selectedProject.Id);
            DaylineResponse.Text = $"Зависимости задачи «{task.Title}» сохранены.";
        }
        catch (Exception ex)
        {
            await ShowMessageAsync("Не удалось сохранить зависимости: " + ex.Message);
        }
    }

    private async void ProjectBoardStage_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox picker || !Guid.TryParse(picker.Tag?.ToString(), out var id)
            || picker.SelectedItem is not ComboBoxItem item) return;
        var stageId = Guid.TryParse(item.Tag?.ToString(), out var parsed) ? parsed : (Guid?)null;
        await _store.UpdateAsync(id, new UpdateTaskRequest(StageId: stageId, ClearStageId: stageId is null));
        await RefreshProjectWorkspaceAsync();
        DaylineResponse.Text = L("Этап задачи обновлён.");
    }

    private async void ProjectBoardStatus_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox picker || !Guid.TryParse(picker.Tag?.ToString(), out var id)
            || picker.SelectedItem is not ComboBoxItem item || item.Tag is not TaskState status) return;
        var allTasks = await _store.GetAllAsync();
        var task = allTasks.FirstOrDefault(x => x.Id == id);
        if (task is null) return;
        if (status == TaskState.Completed)
        {
            var blockers = _projectTaskDependencies
                .Where(x => x.ProjectTaskId == id)
                .Select(x => allTasks.FirstOrDefault(t => t.Id == x.PrerequisiteTaskId))
                .Where(x => x is not null && x.Status != TaskState.Completed)
                .ToList();
            if (blockers.Count > 0)
            {
                var names = string.Join("\n", blockers.Select(x => "• " + x!.Title));
                await ShowMessageAsync("Нельзя завершить задачу: сначала выполни её предшественников.\n\n" + names);
                picker.SelectedIndex = picker.Items.OfType<ComboBoxItem>().ToList()
                    .FindIndex(x => x.Tag is TaskState current && current == task.Status);
                return;
            }
        }
        await _store.UpdateAsync(id, new UpdateTaskRequest(Status: status));
        await RefreshProjectWorkspaceAsync();
        await RefreshAsync();
        DaylineResponse.Text = status == TaskState.Completed
            ? "Задача завершена. Проверены и обновлены разблокированные задачи."
            : "Статус задачи обновлён на доске проекта.";
    }

    private async Task ShowProjectStageDialogAsync(ProjectStage? existing)
    {
        if (_selectedProject is null) return;
        var name = new TextBox { Text = existing?.Name ?? "", PlaceholderText = "Например, Проектирование", MinWidth = 360 };
        var description = new TextBox { Text = existing?.Description ?? "", PlaceholderText = "Краткое описание этапа", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 68 };
        var start = new TextBox { Text = existing?.StartsOn?.ToString("dd.MM.yyyy") ?? "", PlaceholderText = "Начало: дд.мм.гггг" };
        var end = new TextBox { Text = existing?.EndsOn?.ToString("dd.MM.yyyy") ?? "", PlaceholderText = "Завершение: дд.мм.гггг" };
        var status = new ComboBox { MinWidth = 180 };
        status.Items.Add(new ComboBoxItem { Content = "Запланирован", Tag = "Planned" });
        status.Items.Add(new ComboBoxItem { Content = "В работе", Tag = "Active" });
        status.Items.Add(new ComboBoxItem { Content = "Завершён", Tag = "Completed" });
        status.Items.Add(new ComboBoxItem { Content = "Приостановлен", Tag = "OnHold" });
        status.SelectedIndex = existing?.Status switch { "Active" => 1, "Completed" => 2, "OnHold" => 3, _ => 0 };

        var content = new StackPanel { Spacing = 8 };
        content.Children.Add(new TextBlock { Text = "Название этапа" }); content.Children.Add(name);
        content.Children.Add(new TextBlock { Text = "Описание" }); content.Children.Add(description);
        content.Children.Add(new TextBlock { Text = "Даты (необязательно)" });
        content.Children.Add(start); content.Children.Add(end);
        content.Children.Add(new TextBlock { Text = "Статус" }); content.Children.Add(status);
        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = existing is null ? "Новый этап" : "Изменить этап",
            Content = content,
            PrimaryButtonText = "Сохранить",
            CloseButtonText = "Отмена",
            DefaultButton = ContentDialogButton.Primary
        };
        if (await ShowLocalizedDialogAsync(dialog) != ContentDialogResult.Primary) return;
        if (string.IsNullOrWhiteSpace(name.Text))
        {
            await ShowCanvasMessageAsync("У этапа должно быть название.");
            return;
        }

        DateOnly? startDate = null, endDate = null;
        if (!string.IsNullOrWhiteSpace(start.Text))
        {
            if (!DateOnly.TryParseExact(start.Text.Trim(), "dd.MM.yyyy", CultureInfo.GetCultureInfo("ru-RU"), DateTimeStyles.None, out var parsed))
            {
                await ShowCanvasMessageAsync("Не удалось распознать дату начала. Используй формат дд.мм.гггг.");
                return;
            }
            startDate = parsed;
        }
        if (!string.IsNullOrWhiteSpace(end.Text))
        {
            if (!DateOnly.TryParseExact(end.Text.Trim(), "dd.MM.yyyy", CultureInfo.GetCultureInfo("ru-RU"), DateTimeStyles.None, out var parsed))
            {
                await ShowCanvasMessageAsync("Не удалось распознать дату завершения. Используй формат дд.мм.гггг.");
                return;
            }
            endDate = parsed;
        }
        if (startDate is not null && endDate is not null && endDate < startDate)
        {
            await ShowCanvasMessageAsync("Дата завершения не может быть раньше даты начала.");
            return;
        }

        var selectedStatus = (status.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Planned";
        if (existing is null)
            await _projectStageStore.CreateAsync(new CreateProjectStageRequest(_selectedProject.Id, name.Text.Trim(), description.Text.Trim(), startDate, endDate, selectedStatus));
        else
            await _projectStageStore.UpdateAsync(_selectedProject.Id, existing.Id,
                new UpdateProjectStageRequest(name.Text.Trim(), description.Text.Trim(), startDate, endDate, selectedStatus, ClearStartsOn: startDate is null, ClearEndsOn: endDate is null));

        await RefreshProjectWorkspaceAsync();
    }

    private async void CreateProjectStage_Click(object sender, RoutedEventArgs e) =>
        await ShowProjectStageDialogAsync(null);

    private async void EditProjectStage_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedProject is null || sender is not Button button || !Guid.TryParse(button.Tag?.ToString(), out var id)) return;
        var stage = (await _projectStageStore.GetForProjectAsync(_selectedProject.Id)).FirstOrDefault(x => x.Id == id);
        if (stage is not null) await ShowProjectStageDialogAsync(stage);
    }

    private async void DeleteProjectStage_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedProject is null || sender is not Button button || !Guid.TryParse(button.Tag?.ToString(), out var id)) return;
        var stage = (await _projectStageStore.GetForProjectAsync(_selectedProject.Id)).FirstOrDefault(x => x.Id == id);
        if (stage is null) return;
        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = "Удалить этап?",
            Content = $"Этап «{stage.Name}» будет удалён.",
            PrimaryButtonText = "Удалить",
            CloseButtonText = "Отмена",
            DefaultButton = ContentDialogButton.Close
        };
        if (await ShowLocalizedDialogAsync(dialog) != ContentDialogResult.Primary) return;
        var linkedTasks = (await _store.GetAllAsync())
            .Where(x => x.StageId == id && string.Equals(x.Project, _selectedProject.Name, StringComparison.OrdinalIgnoreCase))
            .ToList();
        foreach (var linkedTask in linkedTasks)
            await _store.UpdateAsync(linkedTask.Id, new UpdateTaskRequest(ClearStageId: true));
        await _projectStageStore.DeleteAsync(_selectedProject.Id, id);
        await RefreshProjectWorkspaceAsync();
    }

    private async void CreateProject_Click(object sender, RoutedEventArgs e)

    {

        var nameBox = new TextBox { PlaceholderText = "Например, Lunora Atelier", MinWidth = 340 };

        var descriptionBox = new TextBox { PlaceholderText = "Цель и краткое описание проекта", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 82 };

        var content = new StackPanel { Spacing = 10 };

        content.Children.Add(new TextBlock { Text = "Название проекта", FontSize = 12 });

        content.Children.Add(nameBox);

        content.Children.Add(new TextBlock { Text = "Описание", FontSize = 12 });

        content.Children.Add(descriptionBox);

        var dialog = new ContentDialog

        {

            XamlRoot = Content.XamlRoot,

            Title = "Новый проект",

            Content = content,

            PrimaryButtonText = "Создать",

            CloseButtonText = "Отмена",

            DefaultButton = ContentDialogButton.Primary

        };

        if (await ShowLocalizedDialogAsync(dialog) != ContentDialogResult.Primary) return;

        if (string.IsNullOrWhiteSpace(nameBox.Text))

        {

            DaylineResponse.Text = L("У проекта должно быть название.");

            return;

        }

        var created = await _projectStore.CreateAsync(new CreateProjectRequest(nameBox.Text, descriptionBox.Text));

        await LoadProjectsAsync(created.Id);

        DaylineResponse.Text = $"Создан проект «{created.Name}». Теперь можно прикрепить к нему референсы.";

    }



    private async void RenameProject_Click(object sender, RoutedEventArgs e)

    {

        if (_selectedProject is null) return;

        var nameBox = new TextBox { Text = _selectedProject.Name, MinWidth = 340 };

        var descriptionBox = new TextBox { Text = _selectedProject.Description ?? "", PlaceholderText = "Описание проекта", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 82 };

        var content = new StackPanel { Spacing = 10 };

        content.Children.Add(new TextBlock { Text = "Название", FontSize = 12 });

        content.Children.Add(nameBox);

        content.Children.Add(new TextBlock { Text = "Описание", FontSize = 12 });

        content.Children.Add(descriptionBox);

        var dialog = new ContentDialog

        {

            XamlRoot = Content.XamlRoot,

            Title = "Настройки проекта",

            Content = content,

            PrimaryButtonText = "Сохранить",

            CloseButtonText = "Отмена",

            DefaultButton = ContentDialogButton.Primary

        };

        if (await ShowLocalizedDialogAsync(dialog) != ContentDialogResult.Primary) return;

        if (string.IsNullOrWhiteSpace(nameBox.Text)) return;

        var previousName = _selectedProject.Name;

        var updated = await _projectStore.UpdateAsync(_selectedProject.Id, new UpdateProjectRequest(nameBox.Text.Trim(), descriptionBox.Text));

        if (updated is not null)

        {

            var tasks = await _store.GetAllAsync();

            foreach (var task in tasks.Where(x => string.Equals(x.Project, previousName, StringComparison.OrdinalIgnoreCase)))

                await _store.UpdateAsync(task.Id, new UpdateTaskRequest(Project: updated.Name));

            await LoadProjectsAsync(updated.Id);

        }

    }



    private async void DeleteProject_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedProject is null) return;
        var project = _selectedProject;
        var refs = await _referenceStore.GetForProjectAsync(project.Id);
        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = "Удалить проект?",
            Content = $"Проект «{project.Name}», его этапы, полотно, снимки и {refs.Count} референсов будут удалены. Связанные задачи останутся во входящих без привязки к проекту.",
            PrimaryButtonText = "Удалить проект",
            CloseButtonText = "Отмена",
            DefaultButton = ContentDialogButton.Close
        };
        if (await ShowLocalizedDialogAsync(dialog) != ContentDialogResult.Primary) return;

        var tasks = await _store.GetAllAsync();
        foreach (var task in tasks.Where(x => string.Equals(x.Project, project.Name, StringComparison.OrdinalIgnoreCase)))
        {
            await _taskDependencyStore.DeleteForTaskAsync(task.Id);
            await _store.UpdateAsync(task.Id, new UpdateTaskRequest(ClearProject: true));
        }
        foreach (var reference in refs) await _referenceStore.DeleteAsync(project.Id, reference.Id);
        await _projectStageStore.DeleteForProjectAsync(project.Id);
        foreach (var node in await _canvasStore.GetForProjectAsync(project.Id)) await _canvasStore.DeleteAsync(project.Id, node.Id);
        foreach (var connection in await _canvasConnectionStore.GetForProjectAsync(project.Id)) await _canvasConnectionStore.DeleteAsync(project.Id, connection.Id);
        foreach (var snapshot in await _canvasSnapshotStore.GetForProjectAsync(project.Id)) await _canvasSnapshotStore.DeleteAsync(project.Id, snapshot.Id);

        _canvasUndoByProject.Remove(project.Id);
        _canvasRedoByProject.Remove(project.Id);
        _canvasHistoryLoaded.Remove(project.Id);
        var historyPath = GetCanvasHistoryPath(project.Id);
        if (File.Exists(historyPath)) File.Delete(historyPath);
        var dataRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lunora", "Dayline");
        var projectKey = project.Id.ToString("N");
        foreach (var folder in new[] { "Canvas", "CanvasConnections", "CanvasSnapshots", "CanvasHistory" })
        {
            var file = Path.Combine(dataRoot, folder, projectKey + ".json");
            if (File.Exists(file)) File.Delete(file);
        }
        var referenceFolder = Path.Combine(dataRoot, "References", projectKey);
        if (Directory.Exists(referenceFolder)) Directory.Delete(referenceFolder, true);

        await _projectStore.DeleteAsync(project.Id);
        _selectedProject = null;
        await LoadProjectsAsync();
    }
    private async void AttachReferences_Click(object sender, RoutedEventArgs e)

    {

        if (_selectedProject is null)

        {

            DaylineResponse.Text = L("Сначала создай или выбери проект.");

            return;

        }



        try

        {

            var windowId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(WindowNative.GetWindowHandle(this));

            var picker = new FileOpenPicker(windowId)

            {

                SuggestedStartLocation = PickerLocationId.PicturesLibrary,

                CommitButtonText = L("Прикрепить"),

                ViewMode = PickerViewMode.Thumbnail,

                FileTypeFilter = {

                    ".png", ".jpg", ".jpeg", ".webp", ".gif", ".bmp", ".svg",

                    ".pdf", ".doc", ".docx", ".txt", ".md", ".rtf",

                    ".ppt", ".pptx", ".xls", ".xlsx", ".csv",

                    ".mp4", ".mov", ".webm", ".zip"

                }

            };

            var picked = await picker.PickMultipleFilesAsync();

            if (picked.Count == 0) return;



            var category = (ReferenceCategory.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Референс";

            var notes = string.IsNullOrWhiteSpace(ReferenceNotesInput.Text) ? null : ReferenceNotesInput.Text.Trim();

            var added = 0;

            var skipped = new List<string>();

            foreach (var file in picked)

            {

                var info = new FileInfo(file.Path);

                if (!info.Exists) continue;

                if (info.Length > 100L * 1024 * 1024)

                {

                    skipped.Add($"{Path.GetFileName(file.Path)} (больше 100 МБ)");

                    continue;

                }

                await _referenceStore.AddAsync(new AddProjectReferenceRequest(

                    _selectedProject.Id, file.Path, category, notes));

                added++;

            }



            await LoadReferencesAsync(_selectedProject.Id);

            ReferenceNotesInput.Text = "";

            DaylineResponse.Text = $"Прикреплено файлов: {added}." +

                (skipped.Count > 0 ? $" Пропущено: {string.Join(", ", skipped)}." : "");

        }

        catch (Exception ex)

        {

            DaylineResponse.Text = $"Не удалось прикрепить файлы: {ex.Message}";

        }

    }



    private async void OpenReference_Click(object sender, RoutedEventArgs e)

    {

        if (_selectedProject is null || sender is not Button button ||

            !Guid.TryParse(button.Tag?.ToString(), out var id)) return;

        var reference = (await _referenceStore.GetForProjectAsync(_selectedProject.Id)).FirstOrDefault(x => x.Id == id);

        if (reference is null) return;

        var path = _referenceStore.GetStoredPath(reference);

        if (!File.Exists(path))

        {

            DaylineResponse.Text = L("Файл референса не найден в локальной библиотеке.");

            return;

        }

        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }

        catch (Exception ex) { DaylineResponse.Text = $"Не удалось открыть файл: {ex.Message}"; }

    }



    private async void DeleteReference_Click(object sender, RoutedEventArgs e)

    {

        if (_selectedProject is null || sender is not Button button ||

            !Guid.TryParse(button.Tag?.ToString(), out var id)) return;

        var reference = _references.FirstOrDefault(x => x.Id == id);

        if (reference is null) return;

        var dialog = new ContentDialog

        {

            XamlRoot = Content.XamlRoot,

            Title = "Удалить референс?",

            Content = $"Файл «{reference.FileName}» будет удалён из библиотеки проекта.",

            PrimaryButtonText = "Удалить",

            CloseButtonText = "Отмена",

            DefaultButton = ContentDialogButton.Close

        };

        if (await ShowLocalizedDialogAsync(dialog) != ContentDialogResult.Primary) return;

        await _referenceStore.DeleteAsync(_selectedProject.Id, id);

        await LoadReferencesAsync(_selectedProject.Id);

    }




}
