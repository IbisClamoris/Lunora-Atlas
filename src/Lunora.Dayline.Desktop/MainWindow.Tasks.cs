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
    private async void AddTask_Click(object sender, RoutedEventArgs e) => await AddTaskAsync();



    private async void TaskInput_KeyDown(object sender, KeyRoutedEventArgs e)

    {

        if (e.Key == VirtualKey.Enter)

        {

            e.Handled = true;

            await AddTaskAsync();

        }

    }



    private async Task AddTaskAsync()

    {

        var rawText = TaskInput.Text.Trim();

        if (rawText.Length == 0) return;



        var draft = _textParser.Parse(rawText);

        if (string.IsNullOrWhiteSpace(draft.Title))

            draft = draft with { Title = rawText, DueAt = null, EstimateMinutes = null, Priority = TaskPriority.Normal, Project = null, HasRecognizedDetails = false };



        if (draft.HasRecognizedDetails)

        {

            var details = new StackPanel { Spacing = 7 };

            details.Children.Add(new TextBlock

            {

                Text = draft.Title,

                FontSize = 16,

                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,

                TextWrapping = TextWrapping.Wrap

            });



            if (draft.DueAt is not null)

                details.Children.Add(new TextBlock { Text = $"Срок: {draft.DueAt.Value.ToLocalTime():dd.MM.yyyy HH:mm}" });

            if (draft.EstimateMinutes is not null)

                details.Children.Add(new TextBlock { Text = $"Продолжительность: {draft.EstimateMinutes} мин" });

            details.Children.Add(new TextBlock { Text = $"Приоритет: {draft.Priority switch { TaskPriority.Low => "Низкий", TaskPriority.Normal => "Обычный", TaskPriority.High => "Высокий", TaskPriority.Urgent => "Срочно", _ => "Обычный" }}" });

            if (!string.IsNullOrWhiteSpace(draft.Project))

                details.Children.Add(new TextBlock { Text = $"Проект: {draft.Project}" });

            details.Children.Add(new TextBlock

            {

                Text = $"Исходная запись: {draft.OriginalText}",

                FontSize = 11,

                Foreground = new SolidColorBrush(ThemeColorFromArgb(255, 143, 164, 179)),

                TextWrapping = TextWrapping.Wrap,

                Margin = new Thickness(0, 8, 0, 0)

            });



            var dialog = new ContentDialog

            {

                Title = "Проверь распознанную задачу",

                Content = details,

                PrimaryButtonText = "Добавить задачу",

                CloseButtonText = L("Отмена"),

                DefaultButton = ContentDialogButton.Primary,

                XamlRoot = ((FrameworkElement)Content).XamlRoot

            };



            var result = await ShowLocalizedDialogAsync(dialog);

            if (result != ContentDialogResult.Primary) return;

        }



        var createdTask = await _store.CreateAsync(new CreateTaskRequest(

            draft.Title,

            Notes: draft.HasRecognizedDetails ? $"Исходная запись: {draft.OriginalText}" : null,

            DueAt: draft.DueAt,

            EstimateMinutes: draft.EstimateMinutes,

            Priority: draft.Priority,

            Project: draft.Project));

        var createdInPlanned = _currentView == "planned";
        if (createdInPlanned)
            await _store.UpdateAsync(createdTask.Id, new UpdateTaskRequest(Status: TaskState.Planned));



        TaskInput.Text = string.Empty;

        if (!createdInPlanned && _currentView != "inbox") NavigateInbox_Click(this, new RoutedEventArgs());

        else await RefreshAsync();

        TaskInput.Focus(FocusState.Programmatic);

    }



    private static DaylineTask? FindUniqueTask(IEnumerable<DaylineTask> source, string phrase)

    {

        var query = phrase.Trim().Trim(' ', '"', '«', '»', '.', ',', '!');

        if (query.Length == 0) return null;

        var matches = source.Where(x => x.Title.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();

        return matches.Count == 1 ? matches[0] : null;

    }



    private static string BuildMatchMessage(IEnumerable<DaylineTask> source, string phrase)

    {

        var query = phrase.Trim().Trim(' ', '"', '«', '»', '.', ',', '!');

        var matches = source.Where(x => x.Title.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();

        if (matches.Count == 0) return $"Не нашла задачу «{query}». Проверь название или открой список задач.";

        return $"Нашла несколько похожих задач: {string.Join("; ", matches.Take(5).Select(x => $"«{x.Title}»"))}. Уточни название, чтобы я не изменила не ту.";

    }



    private string FormatTaskList(IReadOnlyList<DaylineTask> tasks, string emptyMessage)

    {

        if (tasks.Count == 0) return emptyMessage;

        var lines = tasks.Take(12).Select(x =>

        {

            var due = x.DueAt is null ? "без срока" : x.DueAt.Value.ToLocalTime().ToString("dd.MM HH:mm");

            return $"• {x.Title} · {due} · {x.PriorityLabel}";

        });

        var suffix = tasks.Count > 12 ? $"\nИ ещё {tasks.Count - 12} задач." : "";

        return $"{FormatTaskCount(tasks.Count)}:\n{string.Join("\n", lines)}{suffix}";

    }



    private string FormatTaskCount(int count)

    {

                if (_uiLanguage == "en") return $"{count} {(count == 1 ? "task" : "tasks")}";

var lastTwo = count % 100;

        var last = count % 10;

        var word = lastTwo is >= 11 and <= 14 ? "задач" : last switch

        {

            1 => "задача",

            2 or 3 or 4 => "задачи",

            _ => "задач"

        };

        return $"{count} {word}";

    }



    private static bool TryGetTaskId(FrameworkElement element, out Guid id)

    {

        id = Guid.Empty;

        return element.Tag is not null && Guid.TryParse(element.Tag.ToString(), out id);

    }



    private async void TaskCheckBox_Click(object sender, RoutedEventArgs e)

    {

        if (sender is not CheckBox checkBox || !TryGetTaskId(checkBox, out var id)) return;

        var newStatus = _currentView == "completed" ? TaskState.Inbox : TaskState.Completed;

        if (_currentView == "completed" && checkBox.IsChecked == true) return;

        if (_currentView != "completed" && checkBox.IsChecked != true) return;

        await _store.UpdateAsync(id, new UpdateTaskRequest(Status: newStatus));

        await RefreshAsync();

    }



    private async void EditTask_Click(object sender, RoutedEventArgs e)

    {

        if (sender is not Button button || !TryGetTaskId(button, out var id)) return;



        var task = (await _store.GetAllAsync()).FirstOrDefault(x => x.Id == id);

        if (task is null) return;



        var titleBox = new TextBox { Header = L("Название"), Text = task.Title, PlaceholderText = L("Что нужно сделать?") };

        var notesBox = new TextBox { Header = L("Заметки"), Text = task.Notes ?? "", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 76, PlaceholderText = L("Дополнительные детали") };

        var projectBox = new TextBox { Header = L("Проект"), Text = task.Project ?? "", PlaceholderText = L("Например, Lunora") };

        var estimateBox = new TextBox { Header = L("Плановая оценка (минуты)"), Text = task.EstimateMinutes?.ToString() ?? "", PlaceholderText = L("Например, 120") };
        var actualMinutesBox = new TextBox { Header = L("Фактически затрачено (минуты)"), Text = task.ActualMinutes?.ToString() ?? "", PlaceholderText = L("Например, 95") };
        var assigneeBox = new TextBox { Header = L("Исполнитель"), Text = task.Assignee ?? "", PlaceholderText = L("Например, Я") };
        ComboBox? stageBox = null;
        if (_selectedProject is not null && string.Equals(task.Project, _selectedProject.Name, StringComparison.OrdinalIgnoreCase))
        {
            var taskStages = await _projectStageStore.GetForProjectAsync(_selectedProject.Id);
            stageBox = new ComboBox { Header = L("Этап проекта"), HorizontalAlignment = HorizontalAlignment.Stretch };
            stageBox.Items.Add(new ComboBoxItem { Content = L("Без этапа"), Tag = "" });
            foreach (var stage in taskStages.OrderBy(x => x.SortOrder))
                stageBox.Items.Add(new ComboBoxItem { Content = stage.Name, Tag = stage.Id.ToString() });
            var selectedStageIndex = task.StageId is null ? 0 : taskStages.ToList().FindIndex(x => x.Id == task.StageId) + 1;
            stageBox.SelectedIndex = selectedStageIndex >= 0 && selectedStageIndex < stageBox.Items.Count ? selectedStageIndex : 0;
        }



        var datePicker = new DatePicker

        {

            Header = L("Срок"),

            Date = task.DueAt?.LocalDateTime ?? DateTime.Now.Date,

            HorizontalAlignment = HorizontalAlignment.Stretch

        };

        var timePicker = new TimePicker

        {

            Header = L("Время"),

            Time = task.DueAt?.LocalDateTime.TimeOfDay ?? new TimeSpan(9, 0, 0),

            HorizontalAlignment = HorizontalAlignment.Stretch

        };

        var noDueDate = new CheckBox { Content = L("Без срока"), IsChecked = task.DueAt is null };

        datePicker.IsEnabled = task.DueAt is not null;

        timePicker.IsEnabled = task.DueAt is not null;

        noDueDate.Checked += (_, _) => { datePicker.IsEnabled = false; timePicker.IsEnabled = false; };

        noDueDate.Unchecked += (_, _) => { datePicker.IsEnabled = true; timePicker.IsEnabled = true; };



        var startDatePicker = new DatePicker
        {
            Header = L("Дата начала задачи"),
            Date = task.StartsAt?.LocalDateTime ?? DateTime.Now.Date,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var noStartDate = new CheckBox { Content = L("Без даты начала"), IsChecked = task.StartsAt is null };
        startDatePicker.IsEnabled = task.StartsAt is not null;
        noStartDate.Checked += (_, _) => startDatePicker.IsEnabled = false;
        noStartDate.Unchecked += (_, _) => startDatePicker.IsEnabled = true;

        var endDatePicker = new DatePicker
        {
            Header = L("Дата завершения задачи"),
            Date = task.EndsAt?.LocalDateTime ?? DateTime.Now.Date,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var noEndDate = new CheckBox { Content = L("Без даты завершения"), IsChecked = task.EndsAt is null };
        endDatePicker.IsEnabled = task.EndsAt is not null;
        noEndDate.Checked += (_, _) => endDatePicker.IsEnabled = false;
        noEndDate.Unchecked += (_, _) => endDatePicker.IsEnabled = true;

        var priorityBox = new ComboBox { Header = L("Приоритет"), HorizontalAlignment = HorizontalAlignment.Stretch };

        var priorityItems = new[]

        {

            new ComboBoxItem { Content = L("Низкий"), Tag = TaskPriority.Low },

            new ComboBoxItem { Content = L("Обычный"), Tag = TaskPriority.Normal },

            new ComboBoxItem { Content = L("Высокий"), Tag = TaskPriority.High },

            new ComboBoxItem { Content = L("Срочно"), Tag = TaskPriority.Urgent }

        };

        foreach (var item in priorityItems) priorityBox.Items.Add(item);

        priorityBox.SelectedItem = priorityItems.First(x => (TaskPriority)x.Tag == task.Priority);



        var statusBox = new ComboBox { Header = L("Статус"), HorizontalAlignment = HorizontalAlignment.Stretch };

        var statusItems = new[]

        {

            new ComboBoxItem { Content = L("Входящая"), Tag = TaskState.Inbox },

            new ComboBoxItem { Content = L("Запланирована"), Tag = TaskState.Planned },

            new ComboBoxItem { Content = L("В работе"), Tag = TaskState.InProgress },

            new ComboBoxItem { Content = L("Выполнена"), Tag = TaskState.Completed },

            new ComboBoxItem { Content = L("Отменена"), Tag = TaskState.Cancelled }

        };

        foreach (var item in statusItems) statusBox.Items.Add(item);

        statusBox.SelectedItem = statusItems.First(x => (TaskState)x.Tag == task.Status);



        var fields = new StackPanel { Spacing = 10 };

        fields.Children.Add(titleBox);

        fields.Children.Add(notesBox);

        fields.Children.Add(projectBox);
        if (stageBox is not null) fields.Children.Add(stageBox);

        fields.Children.Add(estimateBox);
        fields.Children.Add(actualMinutesBox);
        fields.Children.Add(assigneeBox);

        fields.Children.Add(priorityBox);

        fields.Children.Add(statusBox);

        fields.Children.Add(datePicker);

        fields.Children.Add(timePicker);

        fields.Children.Add(noDueDate);

        fields.Children.Add(startDatePicker);
        fields.Children.Add(noStartDate);
        fields.Children.Add(endDatePicker);
        fields.Children.Add(noEndDate);



        var dialog = new ContentDialog

        {

            XamlRoot = Content.XamlRoot,

            Title = L("Редактировать задачу"),

            Content = new ScrollViewer

            {

                Content = fields,

                MaxHeight = 560,

                VerticalScrollBarVisibility = ScrollBarVisibility.Auto

            },

            PrimaryButtonText = L("Сохранить"),

            CloseButtonText = L("Отмена"),

            DefaultButton = ContentDialogButton.Primary

        };



        if (await ShowLocalizedDialogAsync(dialog) != ContentDialogResult.Primary) return;

        if (string.IsNullOrWhiteSpace(titleBox.Text))

        {

            await ShowMessageAsync("Укажи название задачи.");

            return;

        }



        int? estimate = null;

        if (!string.IsNullOrWhiteSpace(estimateBox.Text))

        {

            if (!int.TryParse(estimateBox.Text, out var minutes) || minutes is < 1 or > 1440)

            {

                await ShowMessageAsync("Оценка времени должна быть числом от 1 до 1440 минут.");

                return;

            }

            estimate = minutes;

        }



        DateTimeOffset? dueAt = noDueDate.IsChecked == true

            ? null

            : new DateTimeOffset(datePicker.Date.Date + timePicker.Time);



        DateTimeOffset? startsAt = noStartDate.IsChecked == true
            ? null
            : new DateTimeOffset(startDatePicker.Date.Date);
        DateTimeOffset? endsAt = noEndDate.IsChecked == true
            ? null
            : new DateTimeOffset(endDatePicker.Date.Date);

        if (startsAt is not null && endsAt is not null && endsAt < startsAt)
        {
            await ShowMessageAsync("Дата завершения задачи не может быть раньше даты начала.");
            return;
        }

        int? actualMinutes = null;
        if (!string.IsNullOrWhiteSpace(actualMinutesBox.Text))
        {
            if (!int.TryParse(actualMinutesBox.Text, out var actual) || actual is < 0 or > 100000)
            {
                await ShowMessageAsync("Фактическое время должно быть целым числом от 0 до 100000 минут.");
                return;
            }
            actualMinutes = actual;
        }

        var priority = (TaskPriority)((ComboBoxItem)priorityBox.SelectedItem).Tag;

        var status = (TaskState)((ComboBoxItem)statusBox.SelectedItem).Tag;



        Guid? selectedStageId = null;
        if (stageBox?.SelectedItem is ComboBoxItem stageItem && Guid.TryParse(stageItem.Tag?.ToString(), out var parsedStageId)
            && _selectedProject is not null
            && string.Equals(projectBox.Text.Trim(), _selectedProject.Name, StringComparison.OrdinalIgnoreCase))
            selectedStageId = parsedStageId;

        await _store.UpdateAsync(id, new UpdateTaskRequest(

            Title: titleBox.Text,

            Notes: notesBox.Text,

            DueAt: dueAt,

            EstimateMinutes: estimate,

            Priority: priority,

            Status: status,

            Project: projectBox.Text,
            StageId: selectedStageId,
            ClearStageId: stageBox is not null && selectedStageId is null || (_selectedProject is not null && !string.Equals(projectBox.Text.Trim(), _selectedProject.Name, StringComparison.OrdinalIgnoreCase)),

            ClearDueAt: noDueDate.IsChecked == true,

            ClearEstimateMinutes: string.IsNullOrWhiteSpace(estimateBox.Text),
            StartsAt: startsAt,
            EndsAt: endsAt,
            ClearStartsAt: noStartDate.IsChecked == true,
            ClearEndsAt: noEndDate.IsChecked == true,
            Assignee: assigneeBox.Text.Trim(),
            ClearAssignee: string.IsNullOrWhiteSpace(assigneeBox.Text),
            ActualMinutes: actualMinutes,
            ClearActualMinutes: string.IsNullOrWhiteSpace(actualMinutesBox.Text)));



        await RefreshAsync();
        if (_selectedProject is not null && string.Equals(projectBox.Text.Trim(), _selectedProject.Name, StringComparison.OrdinalIgnoreCase)
            && _canvasNodes.Any(x => x.Kind == "task" && x.TaskId == id))
            await LoadCanvasAsync(_selectedProject.Id);

    }



    private async Task ShowMessageAsync(string message)

    {

        var dialog = new ContentDialog

        {

            XamlRoot = Content.XamlRoot,

            Title = "Проверь данные",

            Content = message,

            CloseButtonText = "Понятно"

        };

        await ShowLocalizedDialogAsync(dialog);

    }



    private async void DeleteTask_Click(object sender, RoutedEventArgs e)

    {

        if (sender is not Button button || !TryGetTaskId(button, out var id)) return;



        var task = (await _store.GetAllAsync()).FirstOrDefault(x => x.Id == id);

        if (task is null) return;



        var dialog = new ContentDialog

        {

            XamlRoot = Content.XamlRoot,

            Title = "Удалить задачу?",

            Content = $"«{task.Title}» будет удалена без возможности восстановления.",

            PrimaryButtonText = "Удалить",

            CloseButtonText = L("Отмена"),

            DefaultButton = ContentDialogButton.Close

        };



        if (await ShowLocalizedDialogAsync(dialog) != ContentDialogResult.Primary) return;

        await _taskDependencyStore.DeleteForTaskAsync(id);
        await _store.DeleteAsync(id);

        await RefreshAsync();

    }


}
