using System.Text.Json;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Lunora.Dayline.Core;
using TaskState = Lunora.Dayline.Core.TaskStatus;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Path = System.IO.Path;
using Windows.System;
using Windows.UI;

namespace Lunora_Dayline_Desktop;

public sealed partial class MainWindow : Window
{    private async Task RefreshProjectWorkspaceAsync()
    {
        if (_selectedProject is null)
        {
            ProjectStagesList.Children.Clear();
            ProjectBoardInbox.Children.Clear();
            ProjectBoardPlanned.Children.Clear();
            ProjectBoardInProgress.Children.Clear();
            ProjectBoardCompleted.Children.Clear();
            ProjectTimelineRows.Children.Clear();
            ProjectTimelineHeader.Children.Clear();
            ProjectAnalyticsStageRows.Children.Clear();
            ProjectAnalyticsSummary.Text = "Выбери проект, чтобы увидеть аналитику.";
            ProjectAnalyticsProgress.Text = "0%";
            ProjectAnalyticsOverdue.Text = "0";
            ProjectAnalyticsBlocked.Text = "0";
            ProjectAnalyticsStages.Text = "0/0";
            ProjectAnalyticsProgressBar.Value = 0;
            ProjectAnalyticsForecast.Text = "Прогноз завершения: пока недостаточно данных";
            ProjectAnalyticsEffort.Text = "План и факт времени";
            ProjectAnalyticsWorkloadRows.Children.Clear();
            ProjectAnalyticsAssignees.Text = "Исполнители пока не назначены";
            ProjectDependencyMapCanvas.Children.Clear();
            _selectedDependencyMapTaskId = null;
            ProjectDependencyMapCanvas.Width = 900;
            ProjectDependencyMapCanvas.Height = 120;
            ProjectDependencyMapSummary.Text = "Выбери проект, чтобы увидеть связи";
            return;
        }

        var stages = await _projectStageStore.GetForProjectAsync(_selectedProject.Id);
        ProjectStagesList.Children.Clear();
        ProjectStagesEmptyLabel.Visibility = stages.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        foreach (var stage in stages.OrderBy(x => x.SortOrder).ThenBy(x => x.CreatedAt))
        {
            var row = new Grid { ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var details = new StackPanel { Spacing = 3 };
            details.Children.Add(new TextBlock
            {
                Text = stage.Name,
                FontSize = 12,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = new SolidColorBrush(ThemeColorFromArgb(255, 231, 238, 243)),
                TextWrapping = TextWrapping.Wrap
            });
            var dateLabel = stage.StartsOn is null && stage.EndsOn is null
                ? "Без дат"
                : $"{stage.StartsOn?.ToString("dd.MM.yyyy") ?? "…"} – {stage.EndsOn?.ToString("dd.MM.yyyy") ?? "…"}";
            var statusLabel = stage.Status switch { "Active" => "В работе", "Completed" => "Завершён", "OnHold" => "Приостановлен", _ => "Запланирован" };
            details.Children.Add(new TextBlock
            {
                Text = $"{statusLabel} · {dateLabel}" + (string.IsNullOrWhiteSpace(stage.Description) ? "" : $" · {stage.Description}"),
                FontSize = 10,
                Foreground = new SolidColorBrush(ThemeColorFromArgb(255, 145, 169, 184)),
                TextWrapping = TextWrapping.Wrap
            });
            Grid.SetColumn(details, 0);
            row.Children.Add(details);

            var edit = new Button { Content = "Изменить", Tag = stage.Id, Padding = new Thickness(8, 5, 8, 5), MinHeight = 28 };
            edit.Click += EditProjectStage_Click;
            Grid.SetColumn(edit, 1);
            row.Children.Add(edit);

            var delete = new Button
            {
                Content = "Удалить", Tag = stage.Id, Padding = new Thickness(8, 5, 8, 5), MinHeight = 28,
                Background = new SolidColorBrush(ThemeColorFromArgb(255, 48, 35, 42)),
                BorderBrush = new SolidColorBrush(ThemeColorFromArgb(255, 101, 64, 74)),
                Foreground = new SolidColorBrush(ThemeColorFromArgb(255, 232, 184, 190))
            };
            delete.Click += DeleteProjectStage_Click;
            Grid.SetColumn(delete, 2);
            row.Children.Add(delete);

            ProjectStagesList.Children.Add(new Border
            {
                Background = new SolidColorBrush(ThemeColorFromArgb(255, 25, 43, 56)),
                BorderBrush = new SolidColorBrush(ThemeColorFromArgb(255, 48, 70, 86)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 8, 10, 8),
                Child = row
            });
        }

        var allTasks = await _store.GetAllAsync();
        var projectTaskIdsForDependencies = allTasks
            .Where(x => string.Equals(x.Project, _selectedProject.Name, StringComparison.OrdinalIgnoreCase))
            .Select(x => x.Id).ToHashSet();
        _projectTaskDependencies = (await _taskDependencyStore.GetAllAsync())
            .Where(x => projectTaskIdsForDependencies.Contains(x.ProjectTaskId) && projectTaskIdsForDependencies.Contains(x.PrerequisiteTaskId))
            .ToList();
        RenderProjectTimeline(stages, allTasks
            .Where(x => string.Equals(x.Project, _selectedProject.Name, StringComparison.OrdinalIgnoreCase)
                && x.Status != TaskState.Cancelled)
            .ToList());

        var projectTasks = allTasks
            .Where(x => string.Equals(x.Project, _selectedProject.Name, StringComparison.OrdinalIgnoreCase)
                && x.Status != TaskState.Cancelled)
            .OrderByDescending(x => x.Priority).ThenBy(x => x.DueAt).ToList();

        var criticalPath = CalculateCriticalPath(projectTasks, _projectTaskDependencies);
        var criticalPathTaskIds = criticalPath.TaskIds;
        RenderProjectAnalytics(projectTasks, stages, _projectTaskDependencies, criticalPathTaskIds, criticalPath.DurationMinutes);
        var dependentsByPrerequisite = _projectTaskDependencies
            .GroupBy(x => x.PrerequisiteTaskId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.ProjectTaskId).Distinct().ToList());

        var lanes = new Dictionary<TaskState, StackPanel>
        {
            [TaskState.Inbox] = ProjectBoardInbox,
            [TaskState.Planned] = ProjectBoardPlanned,
            [TaskState.InProgress] = ProjectBoardInProgress,
            [TaskState.Completed] = ProjectBoardCompleted
        };
        foreach (var lane in lanes.Values) lane.Children.Clear();

        foreach (var state in lanes.Keys)
        {
            var tasks = projectTasks.Where(x => x.Status == state).ToList();
            var lane = lanes[state];
            lane.Children.Add(new TextBlock
            {
                Text = tasks.Count == 0 ? "Нет задач" : $"{tasks.Count} задач",
                FontSize = 9,
                Foreground = new SolidColorBrush(ThemeColorFromArgb(255, 127, 153, 170))
            });

            foreach (var task in tasks)
            {
                var card = new StackPanel { Spacing = 5 };
                card.Children.Add(new TextBlock
                {
                    Text = task.Title,
                    FontSize = 11,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(ThemeColorFromArgb(255, 231, 238, 243)),
                    TextWrapping = TextWrapping.Wrap
                });
                if (task.DueAt is not null)
                    card.Children.Add(new TextBlock
                    {
                        Text = $"Срок: {task.DueAt.Value.ToLocalTime():dd.MM.yyyy}",
                        FontSize = 8,
                        Foreground = new SolidColorBrush(ThemeColorFromArgb(255, 159, 197, 223))
                    });

                var prerequisites = _projectTaskDependencies.Where(x => x.ProjectTaskId == task.Id)
                    .Select(x => projectTasks.FirstOrDefault(t => t.Id == x.PrerequisiteTaskId)).Where(x => x is not null).ToList();
                var blockers = prerequisites.Where(x => x!.Status != TaskState.Completed).ToList();
                if (prerequisites.Count > 0)
                    card.Children.Add(new TextBlock
                    {
                        Text = blockers.Count > 0 ? $"⛓ Блокируется: {blockers.Count} из {prerequisites.Count}" : $"✓ Предшественники выполнены: {prerequisites.Count}",
                        FontSize = 9,
                        Foreground = new SolidColorBrush(blockers.Count > 0 ? ThemeColorFromArgb(255, 232, 177, 115) : ThemeColorFromArgb(255, 126, 190, 155)),
                        TextWrapping = TextWrapping.Wrap
                    });
                if (criticalPathTaskIds.Contains(task.Id))
                    card.Children.Add(new TextBlock
                    {
                        Text = "◆ Критический путь",
                        FontSize = 9,
                        FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                        Foreground = new SolidColorBrush(ThemeColorFromArgb(255, 142, 190, 226))
                    });

                var dateConflicts = prerequisites.Where(p => p is not null &&
                    ((p!.EndsAt is not null && task.StartsAt is not null && p.EndsAt > task.StartsAt) ||
                     (p.DueAt is not null && task.StartsAt is not null && p.DueAt > task.StartsAt))).ToList();
                if (dateConflicts.Count > 0)
                    card.Children.Add(new TextBlock
                    {
                        Text = $"⚠ Конфликт сроков: {dateConflicts.Count}",
                        FontSize = 9,
                        Foreground = new SolidColorBrush(ThemeColorFromArgb(255, 239, 157, 125)),
                        TextWrapping = TextWrapping.Wrap
                    });
                var dependencyButton = new Button { Content = $"⛓ Связи · {prerequisites.Count}", Tag = task.Id, Padding = new Thickness(8, 3, 8, 3), MinHeight = 26, FontSize = 10, HorizontalAlignment = HorizontalAlignment.Left };
                dependencyButton.Click += EditTaskDependencies_Click;
                card.Children.Add(dependencyButton);

                var stagePicker = new ComboBox { MinWidth = 120, MinHeight = 30, HorizontalAlignment = HorizontalAlignment.Stretch, Tag = task.Id };
                stagePicker.Items.Add(new ComboBoxItem { Content = "Без этапа", Tag = "" });
                foreach (var stage in stages.OrderBy(x => x.SortOrder))
                    stagePicker.Items.Add(new ComboBoxItem { Content = stage.Name, Tag = stage.Id.ToString() });
                var taskStageIndex = task.StageId is null ? 0 : stages.ToList().FindIndex(x => x.Id == task.StageId) + 1;
                stagePicker.SelectedIndex = taskStageIndex >= 0 && taskStageIndex < stagePicker.Items.Count ? taskStageIndex : 0;
                stagePicker.SelectionChanged += ProjectBoardStage_SelectionChanged;
                card.Children.Add(stagePicker);

                var statusPicker = new ComboBox { MinWidth = 120, MinHeight = 30, HorizontalAlignment = HorizontalAlignment.Stretch, Tag = task.Id };
                var states = new[]
                {
                    (TaskState.Inbox, "Входящие"),
                    (TaskState.Planned, "Запланировано"),
                    (TaskState.InProgress, "В работе"),
                    (TaskState.Completed, "Выполнено")
                };
                foreach (var item in states)
                    statusPicker.Items.Add(new ComboBoxItem { Content = item.Item2, Tag = item.Item1 });
                statusPicker.SelectedIndex = Array.FindIndex(states, x => x.Item1 == task.Status);
                statusPicker.SelectionChanged += ProjectBoardStatus_SelectionChanged;
                card.Children.Add(statusPicker);

                lane.Children.Add(new Border
                {
                    Background = new SolidColorBrush(ThemeColorFromArgb(255, 28, 43, 56)),
                    BorderBrush = new SolidColorBrush(ThemeColorFromArgb(255, 48, 70, 86)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(8),
                    Child = card
                });
            }
        }

        var blockedCount = projectTasks.Count(t => _projectTaskDependencies.Where(d => d.ProjectTaskId == t.Id)
            .Any(d => projectTasks.Any(p => p.Id == d.PrerequisiteTaskId && p.Status != TaskState.Completed)));
        var dependencyCount = _projectTaskDependencies.Count;
        ProjectBoardSummary.Text = $"{projectTasks.Count} задач · {projectTasks.Count(x => x.Status == TaskState.Completed)} завершено · {dependencyCount} связей · {blockedCount} заблокировано · критический путь: {criticalPathTaskIds.Count} задач";
    }

    private Guid? _selectedDependencyMapTaskId;

    private void RenderProjectDependencyMap(
        IReadOnlyList<DaylineTask> tasks,
        IReadOnlyList<TaskDependency> dependencies,
        IReadOnlySet<Guid> criticalPathTaskIds,
        Guid? selectedTaskId = null)
    {
        ProjectDependencyMapCanvas.Children.Clear();
        var taskById = tasks.ToDictionary(x => x.Id);
        var edges = dependencies.Where(x => taskById.ContainsKey(x.ProjectTaskId) && taskById.ContainsKey(x.PrerequisiteTaskId))
            .Select(x => (From: x.PrerequisiteTaskId, To: x.ProjectTaskId)).Distinct().ToArray();
        var connected = new HashSet<Guid>();
        if (selectedTaskId is Guid selected && taskById.ContainsKey(selected))
        {
            connected.Add(selected);
            var pending = new Stack<Guid>(); pending.Push(selected);
            while (pending.Count > 0)
            {
                var current = pending.Pop();
                foreach (var edge in edges.Where(x => x.From == current || x.To == current))
                {
                    var next = edge.From == current ? edge.To : edge.From;
                    if (connected.Add(next)) pending.Push(next);
                }
            }
        }
        if (edges.Length == 0)
        {
            ProjectDependencyMapCanvas.Width = 900;
            ProjectDependencyMapCanvas.Height = 112;
            ProjectDependencyMapSummary.Text = tasks.Count == 0 ? "В проекте пока нет задач" : "Зависимости не заданы · задачи можно связать в карточке задачи";
            var hint = new TextBlock { Text = "Добавь связи между задачами, и здесь появится схема последовательности работ.", FontSize = 11, Foreground = new SolidColorBrush(ThemeColorFromArgb(255, 145, 169, 184)), VerticalAlignment = VerticalAlignment.Center };
            Canvas.SetLeft(hint, 14); Canvas.SetTop(hint, 40); ProjectDependencyMapCanvas.Children.Add(hint);
            return;
        }

        var outgoing = tasks.ToDictionary(x => x.Id, _ => new List<Guid>());
        var incomingCount = tasks.ToDictionary(x => x.Id, _ => 0);
        foreach (var edge in edges)
        {
            outgoing[edge.From].Add(edge.To);
            incomingCount[edge.To]++;
        }
        var levels = tasks.ToDictionary(x => x.Id, _ => 0);
        var queue = new Queue<Guid>(incomingCount.Where(x => x.Value == 0).Select(x => x.Key));
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            foreach (var next in outgoing[current])
            {
                levels[next] = Math.Max(levels[next], levels[current] + 1);
                incomingCount[next]--;
                if (incomingCount[next] == 0) queue.Enqueue(next);
            }
        }
        var maxLevel = levels.Values.DefaultIfEmpty(0).Max();
        var columns = tasks.GroupBy(x => levels[x.Id]).OrderBy(x => x.Key).ToArray();
        const double nodeWidth = 218, nodeHeight = 86, columnGap = 66, rowGap = 18, left = 18, top = 18;
        var positions = new Dictionary<Guid, (double X, double Y)>();
        foreach (var column in columns)
        {
            var ordered = column.OrderByDescending(x => criticalPathTaskIds.Contains(x.Id)).ThenBy(x => x.DueAt).ThenBy(x => x.Title).ToArray();
            for (var i = 0; i < ordered.Length; i++)
                positions[ordered[i].Id] = (left + column.Key * (nodeWidth + columnGap), top + i * (nodeHeight + rowGap));
        }
        ProjectDependencyMapCanvas.Width = Math.Max(900, left * 2 + (maxLevel + 1) * nodeWidth + maxLevel * columnGap);
        ProjectDependencyMapCanvas.Height = Math.Max(112, top * 2 + columns.Max(x => x.Count()) * (nodeHeight + rowGap));
        var independentCount = tasks.Count(x => !edges.Any(e => e.From == x.Id || e.To == x.Id));
        ProjectDependencyMapSummary.Text = $"{tasks.Count} задач · {edges.Length} связей · {independentCount} независимых · выбери узел для подсветки цепочки";

        foreach (var edge in edges)
        {
            var a = positions[edge.From]; var b = positions[edge.To];
            var highlighted = selectedTaskId is null || (connected.Contains(edge.From) && connected.Contains(edge.To));
            var stroke = new SolidColorBrush(highlighted ? ThemeColorFromArgb(255, 105, 166, 199) : ThemeColorFromArgb(255, 65, 83, 96));
            var line = new Line
            {
                X1 = a.X + nodeWidth, Y1 = a.Y + nodeHeight / 2,
                X2 = b.X - 8, Y2 = b.Y + nodeHeight / 2,
                Stroke = stroke, StrokeThickness = highlighted ? 2.4 : 1.2,
                Opacity = highlighted ? 1 : 0.22
            };
            ProjectDependencyMapCanvas.Children.Add(line);
            var arrow = new Polygon
            {
                Points = new PointCollection { new Windows.Foundation.Point(0, 0), new Windows.Foundation.Point(9, 5), new Windows.Foundation.Point(0, 10) },
                Fill = stroke, Opacity = highlighted ? 1 : 0.22
            };
            Canvas.SetLeft(arrow, b.X - 9); Canvas.SetTop(arrow, b.Y + nodeHeight / 2 - 5);
            ProjectDependencyMapCanvas.Children.Add(arrow);
        }

        var independent = tasks.Where(x => !edges.Any(e => e.From == x.Id || e.To == x.Id)).ToArray();
        if (independent.Length > 0)
        {
            var label = new TextBlock { Text = "НЕЗАВИСИМЫЕ ЗАДАЧИ", FontSize = 8, CharacterSpacing = 70, Foreground = new SolidColorBrush(ThemeColorFromArgb(255, 123, 151, 166)) };
            Canvas.SetLeft(label, left); Canvas.SetTop(label, ProjectDependencyMapCanvas.Height - 17);
            ProjectDependencyMapCanvas.Children.Add(label);
        }
        foreach (var task in tasks)
        {
            var pos = positions[task.Id];
            var critical = criticalPathTaskIds.Contains(task.Id);
            var completed = task.Status == TaskState.Completed;
            var blocked = edges.Any(e => e.To == task.Id && taskById[e.From].Status != TaskState.Completed);
            var isSelected = selectedTaskId == task.Id;
            var isRelated = selectedTaskId is null || connected.Contains(task.Id);
            var accent = completed ? ThemeColorFromArgb(255, 92, 163, 133)
                : blocked ? ThemeColorFromArgb(255, 207, 151, 91)
                : task.Status == TaskState.InProgress ? ThemeColorFromArgb(255, 92, 159, 205)
                : critical ? ThemeColorFromArgb(255, 93, 157, 190)
                : ThemeColorFromArgb(255, 75, 103, 119);
            var openTaskButton = new Button { Content = "Открыть задачу", Tag = task.Id, Padding = new Thickness(7, 1, 7, 1), MinHeight = 22, HorizontalAlignment = HorizontalAlignment.Left, FontSize = 9 };
            openTaskButton.PointerPressed += (_, e) => e.Handled = true;
            openTaskButton.Click += EditTask_Click;
            var nodeContent = new StackPanel { Spacing = 3 };
            nodeContent.Children.Add(new TextBlock { Text = task.Title, FontSize = 10.5, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = new SolidColorBrush(ThemeColorFromArgb(255, 226, 236, 243)), TextTrimming = TextTrimming.CharacterEllipsis });
            nodeContent.Children.Add(new TextBlock { Text = (completed ? "Завершена" : blocked ? "Заблокирована" : task.StatusLabel) + (critical ? " · Критический путь" : ""), FontSize = 9, Foreground = new SolidColorBrush(accent), TextTrimming = TextTrimming.CharacterEllipsis });
            nodeContent.Children.Add(openTaskButton);
            var border = new Border
            {
                Width = nodeWidth, Height = nodeHeight + 24, Padding = new Thickness(9, 6, 9, 5),
                CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(isSelected ? 3 : critical ? 2 : 1),
                BorderBrush = new SolidColorBrush(isSelected ? ThemeColorFromArgb(255, 190, 218, 235) : accent),
                Background = new SolidColorBrush(completed ? ThemeColorFromArgb(255, 28, 53, 49) : blocked ? ThemeColorFromArgb(255, 58, 46, 34) : task.Status == TaskState.InProgress ? ThemeColorFromArgb(255, 29, 52, 68) : critical ? ThemeColorFromArgb(255, 31, 57, 73) : ThemeColorFromArgb(255, 29, 45, 58)),
                Opacity = isRelated ? 1 : 0.3,
                Tag = task.Id,
                Child = nodeContent
            };
            border.PointerPressed += (_, e) =>
            {
                _selectedDependencyMapTaskId = _selectedDependencyMapTaskId == task.Id ? null : task.Id;
                RenderProjectDependencyMap(tasks, dependencies, criticalPathTaskIds, _selectedDependencyMapTaskId);
                e.Handled = true;
            };
            Canvas.SetLeft(border, pos.X); Canvas.SetTop(border, pos.Y);
            ProjectDependencyMapCanvas.Children.Add(border);
        }
        if (_languageInitialized) ApplyLanguageToVisualTree();

    }

    private void RenderProjectAnalytics(
        IReadOnlyList<DaylineTask> tasks,
        IReadOnlyList<ProjectStage> stages,
        IReadOnlyList<TaskDependency> dependencies,
        IReadOnlySet<Guid> criticalPathTaskIds,
        double criticalPathDurationMinutes)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var activeTasks = tasks.Where(x => x.Status != TaskState.Cancelled).ToList();
        var completed = activeTasks.Count(x => x.Status == TaskState.Completed);
        var progress = activeTasks.Count == 0 ? 0 : (int)Math.Round(completed * 100d / activeTasks.Count);
        var overdue = activeTasks.Count(x => x.Status != TaskState.Completed && x.DueAt is not null &&
            DateOnly.FromDateTime(x.DueAt.Value.LocalDateTime) < today);
        var blockedIds = dependencies
            .Where(d => activeTasks.Any(t => t.Id == d.ProjectTaskId) &&
                        activeTasks.Any(t => t.Id == d.PrerequisiteTaskId && t.Status != TaskState.Completed))
            .Select(d => d.ProjectTaskId).Distinct().ToHashSet();
        var completedStages = stages.Count(x => string.Equals(x.Status, "Completed", StringComparison.OrdinalIgnoreCase));
        var activeStages = stages.Count(x => string.Equals(x.Status, "Active", StringComparison.OrdinalIgnoreCase));

        ProjectAnalyticsProgress.Text = $"{progress}%";
        ProjectAnalyticsProgressBar.Value = progress;
        ProjectAnalyticsOverdue.Text = overdue.ToString();
        ProjectAnalyticsBlocked.Text = blockedIds.Count.ToString();
        ProjectAnalyticsStages.Text = $"{completedStages}/{stages.Count}";
        var plannedMinutes = activeTasks.Sum(x => x.EstimateMinutes ?? 0);
        var actualMinutesTotal = activeTasks.Sum(x => x.ActualMinutes ?? 0);
        var tasksWithActuals = activeTasks.Count(x => x.ActualMinutes is not null);
        ProjectAnalyticsSummary.Text = $"{completed} из {activeTasks.Count} задач завершено · {activeStages} этапа в работе · {criticalPathTaskIds.Count} задач на критическом пути";
        ProjectAnalyticsEffort.Text = $"План: {FormatWorkDuration(plannedMinutes)} · Факт: {FormatWorkDuration(actualMinutesTotal)} · учёт времени: {tasksWithActuals}/{activeTasks.Count} задач";
        if (_selectedDependencyMapTaskId is Guid selectedMapId && !activeTasks.Any(x => x.Id == selectedMapId)) _selectedDependencyMapTaskId = null;
        RenderProjectDependencyMap(activeTasks, dependencies, criticalPathTaskIds, _selectedDependencyMapTaskId);

        ProjectAnalyticsStageRows.Children.Clear();
        foreach (var stage in stages.OrderBy(x => x.SortOrder))
        {
            var stageTasks = activeTasks.Where(x => x.StageId == stage.Id).ToList();
            var stageCompleted = stageTasks.Count(x => x.Status == TaskState.Completed);
            var percent = stageTasks.Count == 0 ? 0 : (int)Math.Round(stageCompleted * 100d / stageTasks.Count);
            var row = new StackPanel { Spacing = 3 };
            var header = new Grid { ColumnSpacing = 8 };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var name = new TextBlock { Text = stage.Name, FontSize = 10, Foreground = new SolidColorBrush(ThemeColorFromArgb(255, 190, 207, 218)), TextTrimming = TextTrimming.CharacterEllipsis };
            header.Children.Add(name);
            var value = new TextBlock { Text = $"{stageCompleted}/{stageTasks.Count} · {percent}%", FontSize = 9, Foreground = new SolidColorBrush(ThemeColorFromArgb(255, 132, 164, 184)) };
            Grid.SetColumn(value, 1);
            header.Children.Add(value);
            row.Children.Add(header);
            row.Children.Add(new ProgressBar { Minimum = 0, Maximum = 100, Value = percent, Height = 5, Foreground = new SolidColorBrush(ThemeColorFromArgb(255, 91, 145, 180)), Background = new SolidColorBrush(ThemeColorFromArgb(255, 38, 59, 75)) });
            ProjectAnalyticsStageRows.Children.Add(row);
        }

        ProjectAnalyticsWorkloadRows.Children.Clear();
        var weekStart = today.AddDays(-((int)today.DayOfWeek + 6) % 7);
        var weeklyLoad = Enumerable.Range(0, 4).Select(offset =>
        {
            var start = weekStart.AddDays(offset * 7);
            var end = start.AddDays(7);
            var minutes = activeTasks.Where(x => x.Status != TaskState.Completed)
                .Where(x => x.StartsAt is not null || x.EndsAt is not null || x.DueAt is not null)
                .Where(x => DateOnly.FromDateTime((x.StartsAt ?? x.DueAt ?? x.EndsAt)!.Value.LocalDateTime) < end &&
                            DateOnly.FromDateTime((x.EndsAt ?? x.DueAt ?? x.StartsAt)!.Value.LocalDateTime) >= start)
                .Sum(x => x.EstimateMinutes ?? 0);
            return (Start: start, Minutes: minutes);
        }).ToList();
        var maxWeekly = Math.Max(1, weeklyLoad.Max(x => x.Minutes));
        foreach (var week in weeklyLoad)
        {
            var row = new StackPanel { Spacing = 3 };
            var line = new Grid { ColumnSpacing = 8 };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            line.Children.Add(new TextBlock { Text = $"{week.Start:dd.MM}–{week.Start.AddDays(6):dd.MM}", FontSize = 9, Foreground = new SolidColorBrush(ThemeColorFromArgb(255, 190, 207, 218)) });
            var value = new TextBlock { Text = FormatWorkDuration(week.Minutes), FontSize = 9, Foreground = new SolidColorBrush(ThemeColorFromArgb(255, 132, 164, 184)) };
            Grid.SetColumn(value, 1); line.Children.Add(value); row.Children.Add(line);
            row.Children.Add(new ProgressBar { Minimum = 0, Maximum = maxWeekly, Value = week.Minutes, Height = 5, Foreground = new SolidColorBrush(ThemeColorFromArgb(255, 91, 145, 180)), Background = new SolidColorBrush(ThemeColorFromArgb(255, 38, 59, 75)) });
            ProjectAnalyticsWorkloadRows.Children.Add(row);
        }

        var undatedTasks = activeTasks
            .Where(x => x.Status != TaskState.Completed &&
                        x.StartsAt is null && x.EndsAt is null && x.DueAt is null)
            .ToList();
        var undatedMinutes = undatedTasks.Sum(x => x.EstimateMinutes ?? 0);
        var undatedRow = new StackPanel { Spacing = 3, Margin = new Thickness(0, 3, 0, 0) };
        var undatedHeader = new Grid { ColumnSpacing = 8 };
        undatedHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        undatedHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        undatedHeader.Children.Add(new TextBlock
        {
            Text = $"Без даты · {undatedTasks.Count} задач",
            FontSize = 9,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = new SolidColorBrush(ThemeColorFromArgb(255, 218, 190, 145))
        });
        var undatedValue = new TextBlock
        {
            Text = FormatWorkDuration(undatedMinutes),
            FontSize = 9,
            Foreground = new SolidColorBrush(ThemeColorFromArgb(255, 218, 190, 145))
        };
        Grid.SetColumn(undatedValue, 1);
        undatedHeader.Children.Add(undatedValue);
        undatedRow.Children.Add(undatedHeader);
        if (undatedTasks.Count == 0)
        {
            undatedRow.Children.Add(new TextBlock
            {
                Text = "Все незавершённые задачи распределены по датам",
                FontSize = 9,
                Foreground = new SolidColorBrush(ThemeColorFromArgb(255, 145, 169, 184))
            });
        }
        else
        {
            foreach (var undatedTask in undatedTasks)
            {
                var taskRow = new Grid { ColumnSpacing = 8 };
                taskRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                taskRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
                taskRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var taskName = new TextBlock
                {
                    Text = undatedTask.Title,
                    FontSize = 9,
                    Foreground = new SolidColorBrush(ThemeColorFromArgb(255, 190, 207, 218)),
                    VerticalAlignment = VerticalAlignment.Center,
                    TextWrapping = TextWrapping.Wrap
                };
                taskRow.Children.Add(taskName);
                var scheduleDate = new DatePicker
                {
                    Date = weekStart.AddDays(7).ToDateTime(TimeOnly.MinValue),
                    MinWidth = 130,
                    FontSize = 10,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(scheduleDate, 1);
                taskRow.Children.Add(scheduleDate);
                var scheduleButton = new Button
                {
                    Content = "Запланировать",
                    Tag = new UndatedTaskScheduleTarget(undatedTask.Id, scheduleDate),
                    Padding = new Thickness(8, 4, 8, 4),
                    MinHeight = 28,
                    VerticalAlignment = VerticalAlignment.Center
                };
                scheduleButton.Click += ScheduleUndatedTask_Click;
                Grid.SetColumn(scheduleButton, 2);
                taskRow.Children.Add(scheduleButton);
                undatedRow.Children.Add(taskRow);
            }
        }
        ProjectAnalyticsWorkloadRows.Children.Add(undatedRow);

        var assigneeGroups = activeTasks.Where(x => !string.IsNullOrWhiteSpace(x.Assignee))
            .GroupBy(x => x.Assignee!.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => $"{g.Key}: {FormatWorkDuration(g.Sum(x => x.EstimateMinutes ?? 0))}")
            .ToList();
        ProjectAnalyticsAssignees.Text = assigneeGroups.Count == 0 ? "Исполнители пока не назначены" : string.Join(" · ", assigneeGroups);

        var remainingCriticalCount = activeTasks.Count(x => criticalPathTaskIds.Contains(x.Id) && x.Status != TaskState.Completed);
        var forecastLabel = remainingCriticalCount == 0
            ? "Прогноз завершения: проект завершён"
            : criticalPathDurationMinutes > 0
                ? $"Прогноз завершения: {AddWorkingMinutes(DateTime.Now, criticalPathDurationMinutes):dd.MM.yyyy} · {FormatWorkDuration(criticalPathDurationMinutes)} оставшейся работы"
                : "Прогноз завершения: недостаточно оценок длительности";
        ProjectAnalyticsForecast.Text = forecastLabel;
    }

    private sealed record UndatedTaskScheduleTarget(Guid TaskId, DatePicker DatePicker);

    private async void ScheduleUndatedTask_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not UndatedTaskScheduleTarget target) return;
        var task = (await _store.GetAllAsync()).FirstOrDefault(x => x.Id == target.TaskId);
        if (task is null) return;

        var selectedDate = target.DatePicker.Date.Date;
        var start = new DateTimeOffset(selectedDate.AddHours(9), TimeZoneInfo.Local.GetUtcOffset(selectedDate.AddHours(9)));
        var end = new DateTimeOffset(selectedDate.AddHours(17), TimeZoneInfo.Local.GetUtcOffset(selectedDate.AddHours(17)));
        await _store.UpdateAsync(task.Id, new UpdateTaskRequest(StartsAt: start, EndsAt: end));
        await RefreshProjectWorkspaceAsync();
        await RefreshAsync();
        DaylineResponse.Text = $"Задача «{task.Title}» запланирована на {selectedDate:dd.MM.yyyy}.";
    }

    private sealed record CriticalPathResult(HashSet<Guid> TaskIds, double DurationMinutes);

    private static CriticalPathResult CalculateCriticalPath(
        IReadOnlyList<DaylineTask> tasks, IReadOnlyList<TaskDependency> dependencies)
    {
        if (tasks.Count == 0) return new CriticalPathResult([], 0);

        var taskById = tasks.ToDictionary(x => x.Id);
        var predecessors = tasks.ToDictionary(x => x.Id, _ => new List<Guid>());
        var successors = tasks.ToDictionary(x => x.Id, _ => new List<Guid>());
        foreach (var dependency in dependencies)
        {
            if (!taskById.ContainsKey(dependency.ProjectTaskId) ||
                !taskById.ContainsKey(dependency.PrerequisiteTaskId)) continue;
            predecessors[dependency.ProjectTaskId].Add(dependency.PrerequisiteTaskId);
            successors[dependency.PrerequisiteTaskId].Add(dependency.ProjectTaskId);
        }

        double DurationMinutes(DaylineTask task)
        {
            if (task.Status == TaskState.Completed) return 0;
            if (task.EstimateMinutes is > 0) return task.EstimateMinutes.Value;
            if (task.StartsAt is not null && task.EndsAt is not null)
                return Math.Max(480, (task.EndsAt.Value.Date - task.StartsAt.Value.Date).TotalDays * 480 + 480);
            return 480; // явная базовая оценка: один рабочий день
        }

        var durations = taskById.ToDictionary(x => x.Key, x => DurationMinutes(x.Value));
        var forward = new Dictionary<Guid, double>();
        var backward = new Dictionary<Guid, double>();
        var visiting = new HashSet<Guid>();

        double Forward(Guid id)
        {
            if (forward.TryGetValue(id, out var value)) return value;
            if (!visiting.Add(id)) return durations[id];
            value = durations[id] + (predecessors[id].Count == 0 ? 0 : predecessors[id].Max(Forward));
            visiting.Remove(id);
            forward[id] = value;
            return value;
        }

        double Backward(Guid id)
        {
            if (backward.TryGetValue(id, out var value)) return value;
            value = durations[id] + (successors[id].Count == 0 ? 0 : successors[id].Max(Backward));
            backward[id] = value;
            return value;
        }

        var total = tasks.Max(x => Forward(x.Id));
        var criticalIds = tasks
            .Where(x => durations[x.Id] > 0 &&
                Math.Abs(Forward(x.Id) + Backward(x.Id) - durations[x.Id] - total) < 0.0001)
            .Select(x => x.Id).ToHashSet();
        return new CriticalPathResult(criticalIds, total);
    }

    private static DateTime AddWorkingMinutes(DateTime start, double minutes)
    {
        var current = start;
        var remaining = minutes;
        while (remaining > 0.01)
        {
            if (current.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
            {
                current = current.Date.AddDays(current.DayOfWeek == DayOfWeek.Saturday ? 2 : 1).AddHours(9);
                continue;
            }
            if (current.Hour < 9) current = current.Date.AddHours(9);
            if (current.Hour >= 17)
            {
                current = current.Date.AddDays(1).AddHours(9);
                continue;
            }
            var available = (current.Date.AddHours(17) - current).TotalMinutes;
            var consumed = Math.Min(remaining, available);
            current = current.AddMinutes(consumed);
            remaining -= consumed;
            if (remaining > 0.01 && current.Hour >= 17)
                current = current.Date.AddDays(1).AddHours(9);
        }
        return current;
    }

    private string FormatWorkDuration(double minutes)
    {
        var hours = (int)Math.Ceiling(minutes / 60d);
        var days = hours / 8;
        var remainingHours = hours % 8;
        if (_uiLanguage == "en") return days > 0 ? $"{days} workdays {remainingHours} h" : $"{hours} h";
        return days > 0 ? $"{days} раб. дн. {remainingHours} ч" : $"{hours} ч";
    }

    private void ScrollMainToElement(FrameworkElement target)
    {
        if (target is null || MainScroll is null) return;
        MainScroll.UpdateLayout();
        target.UpdateLayout();
        var position = target.TransformToVisual(MainScroll).TransformPoint(new Windows.Foundation.Point(0, 0));
        var offset = Math.Clamp(MainScroll.VerticalOffset + position.Y - 20, 0, MainScroll.ScrollableHeight);
        MainScroll.ChangeView(null, offset, null, false);
    }

    private void JumpToCanvas_Click(object sender, RoutedEventArgs e)
    {
        ScrollMainToElement(ProjectCanvasSection);
    }

    private void JumpToTimeline_Click(object sender, RoutedEventArgs e)
    {
        ScrollMainToElement(ProjectTimelineSection);
    }

    private async void UndoTimelineChange_Click(object sender, RoutedEventArgs e) => await UndoLastTimelineChangeAsync();

    private async Task SaveTimelineChangeAsync(DaylineTask before, DateTimeOffset? newStart, DateTimeOffset? newEnd, DateTimeOffset? newDue)
    {
        var history = new List<TimelineChangeEntry>();
        if (File.Exists(TimelineChangePath))
        {
            await using var input = File.OpenRead(TimelineChangePath);
            history = await JsonSerializer.DeserializeAsync<List<TimelineChangeEntry>>(input) ?? [];
        }
        history.Add(new TimelineChangeEntry(Guid.NewGuid(), DateTimeOffset.Now, _selectedProject?.Name ?? before.Project ?? "Проект", before.Id, before.Title, before.StartsAt, before.EndsAt, before.DueAt, newStart, newEnd, newDue));
        Directory.CreateDirectory(Path.GetDirectoryName(TimelineChangePath)!);
        var temp = TimelineChangePath + ".tmp";
        await using (var output = File.Create(temp)) await JsonSerializer.SerializeAsync(output, history, new JsonSerializerOptions { WriteIndented = true });
        File.Move(temp, TimelineChangePath, true);
    }

    private async Task UndoLastTimelineChangeAsync()
    {
        if (!File.Exists(TimelineChangePath)) { await ShowMessageAsync("Изменений временной шкалы пока нет."); return; }
        var history = new List<TimelineChangeEntry>();
        await using (var input = File.OpenRead(TimelineChangePath)) history = await JsonSerializer.DeserializeAsync<List<TimelineChangeEntry>>(input) ?? [];
        var index = history.FindLastIndex(x => x.UndoneAt is null);
        if (index < 0) { await ShowMessageAsync("Нет изменений, которые можно отменить."); return; }
        var entry = history[index];
        var live = (await _store.GetAllAsync()).FirstOrDefault(x => x.Id == entry.TaskId);
        if (live is null || live.StartsAt != entry.NewStart || live.EndsAt != entry.NewEnd || live.DueAt != entry.NewDue)
        {
            await ShowMessageAsync("Задача была изменена после этого действия. Отмена остановлена, чтобы не затереть новые данные."); return;
        }
        var confirm = new ContentDialog { XamlRoot = Content.XamlRoot, Title = "Отменить последнее изменение?", Content = $"{entry.TaskTitle}\n\nНачало: {entry.NewStart?.ToLocalTime().ToString("dd.MM.yyyy HH:mm") ?? "не задано"} → {entry.PreviousStart?.ToLocalTime().ToString("dd.MM.yyyy HH:mm") ?? "не задано"}\nЗавершение: {entry.NewEnd?.ToLocalTime().ToString("dd.MM.yyyy HH:mm") ?? "не задано"} → {entry.PreviousEnd?.ToLocalTime().ToString("dd.MM.yyyy HH:mm") ?? "не задано"}\nДедлайн: {entry.NewDue?.ToLocalTime().ToString("dd.MM.yyyy HH:mm") ?? "не задан"} → {entry.PreviousDue?.ToLocalTime().ToString("dd.MM.yyyy HH:mm") ?? "не задан"}", PrimaryButtonText = "Отменить изменение", CloseButtonText = "Оставить как есть", DefaultButton = ContentDialogButton.Close };
        if (await ShowLocalizedDialogAsync(confirm) != ContentDialogResult.Primary) return;
        live = (await _store.GetAllAsync()).FirstOrDefault(x => x.Id == entry.TaskId);
        if (live is null || live.StartsAt != entry.NewStart || live.EndsAt != entry.NewEnd || live.DueAt != entry.NewDue) { await ShowMessageAsync("Задача успела измениться. Отмена не выполнена."); return; }
        await _store.UpdateAsync(entry.TaskId, new UpdateTaskRequest(StartsAt: entry.PreviousStart, EndsAt: entry.PreviousEnd, DueAt: entry.PreviousDue, ClearStartsAt: entry.PreviousStart is null, ClearEndsAt: entry.PreviousEnd is null, ClearDueAt: entry.PreviousDue is null));
        history[index] = entry with { UndoneAt = DateTimeOffset.Now };
        var temp = TimelineChangePath + ".tmp";
        await using (var output = File.Create(temp)) await JsonSerializer.SerializeAsync(output, history, new JsonSerializerOptions { WriteIndented = true });
        File.Move(temp, TimelineChangePath, true);
        await RefreshProjectWorkspaceAsync();
        if (_selectedProject is not null) await LoadCanvasAsync(_selectedProject.Id);
        await ShowMessageAsync("Последнее изменение временной шкалы отменено.");
    }

    private void RenderProjectTimeline(IReadOnlyList<ProjectStage> stages, IReadOnlyList<DaylineTask> tasks)
    {
        ProjectTimelineRows.Children.Clear();
        ProjectTimelineHeader.Children.Clear();

        var scheduledTasks = tasks.Where(x => x.StartsAt is not null || x.EndsAt is not null || x.DueAt is not null).ToList();
        var dates = stages.SelectMany(x => new[] { x.StartsOn, x.EndsOn })
            .Where(x => x is not null).Select(x => x!.Value)
            .Concat(scheduledTasks.SelectMany(x => new[]
            {
                x.StartsAt is null ? (DateOnly?)null : DateOnly.FromDateTime(x.StartsAt.Value.LocalDateTime),
                x.EndsAt is null ? (DateOnly?)null : DateOnly.FromDateTime(x.EndsAt.Value.LocalDateTime),
                x.DueAt is null ? (DateOnly?)null : DateOnly.FromDateTime(x.DueAt.Value.LocalDateTime)
            }).Where(x => x is not null).Select(x => x!.Value))
            .ToList();

        var today = DateOnly.FromDateTime(DateTime.Today);
        var rangeStart = dates.Count == 0 ? today : dates.Min();
        var rangeEnd = dates.Count == 0 ? today.AddDays(30) : dates.Max();
        rangeStart = rangeStart.AddDays(-3);
        rangeEnd = rangeEnd.AddDays(3);
        // Keep the current date visible even when all scheduled work is in the past or future.
        rangeStart = rangeStart < today.AddDays(-3) ? rangeStart : today.AddDays(-3);
        rangeEnd = rangeEnd > today.AddDays(3) ? rangeEnd : today.AddDays(3);
        if (rangeEnd <= rangeStart) rangeEnd = rangeStart.AddDays(14);

        const double timelineWidth = 900;
        const double labelWidth = 190;
        const double rowHeight = 32;
        var totalDays = Math.Max(1, rangeEnd.DayNumber - rangeStart.DayNumber);
        double Position(DateOnly date) => Math.Clamp((date.DayNumber - rangeStart.DayNumber) / (double)totalDays * timelineWidth, 0, timelineWidth);

        for (var date = rangeStart; date <= rangeEnd; date = date.AddDays(7))
        {
            var x = Position(date);
            ProjectTimelineHeader.Children.Add(new Line
            {
                X1 = x, X2 = x, Y1 = 0, Y2 = 25,
                Stroke = new SolidColorBrush(ThemeColorFromArgb(255, 48, 70, 86)),
                StrokeThickness = 1
            });
            var label = new TextBlock
            {
                Text = date.ToString("dd.MM", CultureInfo.GetCultureInfo("ru-RU")),
                FontSize = 9,
                Foreground = new SolidColorBrush(ThemeColorFromArgb(255, 145, 169, 184))
            };
            Canvas.SetLeft(label, Math.Min(x + 3, timelineWidth - 38));
            Canvas.SetTop(label, 5);
            ProjectTimelineHeader.Children.Add(label);
        }

        var todayX = Position(today);
        ProjectTimelineHeader.Children.Add(new Line
        {
            X1 = todayX, X2 = todayX, Y1 = 0, Y2 = 27,
            Stroke = new SolidColorBrush(ThemeColorFromArgb(255, 104, 198, 220)),
            StrokeThickness = 2
        });
        var todayLabel = new TextBlock
        {
            Text = "СЕГОДНЯ",
            FontSize = 8,
            FontWeight = Microsoft.UI.Text.FontWeights.Bold,
            Foreground = new SolidColorBrush(ThemeColorFromArgb(255, 132, 218, 235))
        };
        Canvas.SetLeft(todayLabel, Math.Clamp(todayX + 4, 2, timelineWidth - 54));
        Canvas.SetTop(todayLabel, 16);
        ProjectTimelineHeader.Children.Add(todayLabel);

        void AddRow(string title, string meta, Action<Canvas> draw)
        {
            var row = new Grid { ColumnSpacing = 8, Height = rowHeight };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(labelWidth) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(timelineWidth) });
            var labels = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
            labels.Children.Add(new TextBlock
            {
                Text = title, FontSize = 10,
                Foreground = new SolidColorBrush(ThemeColorFromArgb(255, 225, 235, 242)),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            if (!string.IsNullOrWhiteSpace(meta))
                labels.Children.Add(new TextBlock
                {
                    Text = meta, FontSize = 8,
                    Foreground = new SolidColorBrush(ThemeColorFromArgb(255, 127, 153, 170)),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
            row.Children.Add(labels);

            var lane = new Canvas { Width = timelineWidth, Height = rowHeight, Background = new SolidColorBrush(ThemeColorFromArgb(255, 16, 30, 42)) };
            Grid.SetColumn(lane, 1);
            row.Children.Add(lane);
            var pastWidth = Position(today);
            if (pastWidth > 0)
            {
                lane.Children.Add(new Border
                {
                    Width = pastWidth, Height = rowHeight,
                    Background = new SolidColorBrush(ThemeColorFromArgb(255, 12, 24, 34)),
                    IsHitTestVisible = false
                });
            }
            draw(lane);
            lane.Children.Add(new Line
            {
                X1 = pastWidth, X2 = pastWidth, Y1 = 0, Y2 = rowHeight,
                Stroke = new SolidColorBrush(ThemeColorFromArgb(255, 104, 198, 220)),
                StrokeThickness = 2,
                IsHitTestVisible = false
            });
            ProjectTimelineRows.Children.Add(row);
        }

        foreach (var stage in stages.OrderBy(x => x.SortOrder).ThenBy(x => x.CreatedAt))
        {
            var statusText = stage.Status switch
            {
                "Active" => "В работе",
                "Completed" => "Завершён",
                "OnHold" => "Приостановлен",
                _ => "Запланирован"
            };
            var meta = $"{statusText} · {stage.StartsOn?.ToString("dd.MM") ?? "…"} – {stage.EndsOn?.ToString("dd.MM") ?? "…"}";
            AddRow(stage.Name, meta, lane =>
            {
                if (stage.StartsOn is null && stage.EndsOn is null) return;
                var start = stage.StartsOn ?? rangeStart;
                var end = stage.EndsOn ?? rangeEnd;
                var left = Position(start);
                var right = Position(end);
                var bar = new Border
                {
                    Height = 14,
                    Width = Math.Max(8, right - left),
                    CornerRadius = new CornerRadius(5),
                    Background = new SolidColorBrush(stage.Status switch
                    {
                        "Completed" => ThemeColorFromArgb(255, 77, 132, 119),
                        "Active" => ThemeColorFromArgb(255, 70, 133, 174),
                        "OnHold" => ThemeColorFromArgb(255, 126, 112, 82),
                        _ => ThemeColorFromArgb(255, 65, 91, 112)
                    })
                };
                Canvas.SetLeft(bar, left);
                Canvas.SetTop(bar, 9);
                lane.Children.Add(bar);
            });
        }

        foreach (var task in scheduledTasks.OrderBy(x => x.StartsAt ?? x.DueAt ?? x.EndsAt))
        {
            var start = task.StartsAt is null ? (DateOnly?)null : DateOnly.FromDateTime(task.StartsAt.Value.LocalDateTime);
            var end = task.EndsAt is null ? (DateOnly?)null : DateOnly.FromDateTime(task.EndsAt.Value.LocalDateTime);
            var due = task.DueAt is null ? (DateOnly?)null : DateOnly.FromDateTime(task.DueAt.Value.LocalDateTime);
            var meta = start is not null || end is not null
                ? $"Период · {start?.ToString("dd.MM.yyyy") ?? "…"} – {end?.ToString("dd.MM.yyyy") ?? "…"}" + (due is not null ? $" · Дедлайн {due:dd.MM}" : "")
                : $"Контрольная дата · {due:dd.MM.yyyy}";
            AddRow("↳ " + task.Title, meta, lane =>
            {
                var taskColor = task.Status switch
                {
                    TaskState.Completed => ThemeColorFromArgb(255, 77, 132, 119),
                    TaskState.InProgress => ThemeColorFromArgb(255, 70, 133, 174),
                    _ => ThemeColorFromArgb(255, 105, 129, 148)
                };

                if (start is not null || end is not null)
                {
                    var first = start ?? end!.Value;
                    var last = end ?? start!.Value;
                    var left = Position(first);
                    var right = Position(last);
                    var bar = new Border
                    {
                        Height = 14,
                        Width = Math.Max(12, right - left),
                        CornerRadius = new CornerRadius(5),
                        Background = new SolidColorBrush(taskColor),
                        BorderBrush = new SolidColorBrush(ThemeColorFromArgb(255, 155, 190, 211)),
                        BorderThickness = new Thickness(0, 0, 3, 0),
                        Tag = task.Id
                    };
                    Canvas.SetLeft(bar, left);
                    Canvas.SetTop(bar, 9);
                    lane.Children.Add(bar);

                    // Drag the whole bar to shift its schedule; the editor remains available for exact dates and duration.
                    var dragStartX = 0d;
                    var originalLeft = left;
                    var originalStart = first;
                    var originalEnd = last;
                    var moved = false;
                    var dragging = false;
                    bar.PointerPressed += (_, e) =>
                    {
                        dragging = true;
                        dragStartX = e.GetCurrentPoint(lane).Position.X;
                        originalLeft = Canvas.GetLeft(bar);
                        moved = false;
                        bar.CapturePointer(e.Pointer);
                        e.Handled = true;
                    };
                    bar.PointerMoved += (_, e) =>
                    {
                        if (!dragging) return;
                        var currentX = e.GetCurrentPoint(lane).Position.X;
                        var delta = currentX - dragStartX;
                        if (Math.Abs(delta) > 2) moved = true;
                        Canvas.SetLeft(bar, Math.Clamp(originalLeft + delta, 0, timelineWidth - bar.Width));
                        e.Handled = true;
                    };
                    bar.PointerReleased += async (_, e) =>
                    {
                        if (!dragging) return;
                        bar.ReleasePointerCaptures();
                        dragging = false;
                        if (!moved) return;
                        var deltaX = Canvas.GetLeft(bar) - originalLeft;
                        var deltaDays = (int)Math.Round(deltaX / timelineWidth * totalDays);
                        if (deltaDays == 0) { Canvas.SetLeft(bar, originalLeft); return; }
                        var shiftedStart = originalStart.AddDays(deltaDays);
                        var shiftedEnd = originalEnd.AddDays(deltaDays);
                        var startTime = task.StartsAt?.LocalDateTime.TimeOfDay ?? TimeSpan.Zero;
                        var endTime = task.EndsAt?.LocalDateTime.TimeOfDay ?? TimeSpan.Zero;
                        DateTimeOffset? shiftedDue = task.DueAt?.AddDays(deltaDays);
                        var proposedStart = new DateTimeOffset(shiftedStart.ToDateTime(TimeOnly.FromTimeSpan(startTime)), task.StartsAt?.Offset ?? DateTimeOffset.Now.Offset);
                        var proposedEnd = new DateTimeOffset(shiftedEnd.ToDateTime(TimeOnly.FromTimeSpan(endTime)), task.EndsAt?.Offset ?? DateTimeOffset.Now.Offset);
                        var dragPreview = new ContentDialog { XamlRoot = Content.XamlRoot, Title = "Перенести задачу?", Content = $"{task.Title}\n\nНачало: {task.StartsAt?.ToLocalTime().ToString("dd.MM.yyyy HH:mm") ?? "не задано"} → {proposedStart.ToLocalTime():dd.MM.yyyy HH:mm}\nЗавершение: {task.EndsAt?.ToLocalTime().ToString("dd.MM.yyyy HH:mm") ?? "не задано"} → {proposedEnd.ToLocalTime():dd.MM.yyyy HH:mm}\nДедлайн: {task.DueAt?.ToLocalTime().ToString("dd.MM.yyyy HH:mm") ?? "не задан"} → {shiftedDue?.ToLocalTime().ToString("dd.MM.yyyy HH:mm") ?? "не задан"}", PrimaryButtonText = "Применить", CloseButtonText = "Отмена", DefaultButton = ContentDialogButton.Close };
                        if (await ShowLocalizedDialogAsync(dragPreview) != ContentDialogResult.Primary) { Canvas.SetLeft(bar, originalLeft); return; }
                        try
                        {
                            var prerequisites = _projectTaskDependencies.Where(d => d.ProjectTaskId == task.Id)
                                .Select(d => tasks.FirstOrDefault(t => t.Id == d.PrerequisiteTaskId)).Where(t => t is not null).ToArray();
                            var blockedByLaterPrerequisite = prerequisites.Any(t => t!.EndsAt is not null && shiftedStart < DateOnly.FromDateTime(t.EndsAt.Value.LocalDateTime));
                            if (blockedByLaterPrerequisite)
                            {
                                Canvas.SetLeft(bar, originalLeft);
                                await ShowMessageAsync("Перенос отклонён: новая дата начала окажется раньше завершения одной из задач-предшественников.");
                                return;
                            }
                            await _store.UpdateAsync(task.Id, new UpdateTaskRequest(
                                StartsAt: task.StartsAt is null ? new DateTimeOffset(shiftedStart.ToDateTime(TimeOnly.FromTimeSpan(startTime))) : new DateTimeOffset(shiftedStart.ToDateTime(TimeOnly.FromTimeSpan(startTime))),
                                EndsAt: task.EndsAt is null ? new DateTimeOffset(shiftedEnd.ToDateTime(TimeOnly.FromTimeSpan(endTime))) : new DateTimeOffset(shiftedEnd.ToDateTime(TimeOnly.FromTimeSpan(endTime))),
                                DueAt: shiftedDue));
                            await SaveTimelineChangeAsync(task, proposedStart, proposedEnd, shiftedDue);
                            await RefreshProjectWorkspaceAsync();
                            if (_selectedProject is not null) await LoadCanvasAsync(_selectedProject.Id);
                        }
                        catch (Exception ex)
                        {
                            Canvas.SetLeft(bar, originalLeft);
                            await ShowMessageAsync("Не удалось перенести задачу: " + ex.Message);
                        }
                        e.Handled = true;
                    };

                    // Dedicated right-edge grip changes only the task end date after a preview/confirmation.
                    var resizeGrip = new Border
                    {
                        Width = 9, Height = 14, CornerRadius = new CornerRadius(0, 5, 5, 0),
                        Background = new SolidColorBrush(ThemeColorFromArgb(255, 190, 215, 231)),
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Tag = task.Id
                    };
                    Canvas.SetLeft(resizeGrip, left + Math.Max(0, right - left) - 5);
                    Canvas.SetTop(resizeGrip, 9);
                    lane.Children.Add(resizeGrip);
                    var resizing = false;
                    var resizeStartX = 0d;
                    var originalWidth = bar.Width;
                    resizeGrip.PointerPressed += (_, e) =>
                    {
                        resizing = true;
                        resizeStartX = e.GetCurrentPoint(lane).Position.X;
                        originalWidth = bar.Width;
                        resizeGrip.CapturePointer(e.Pointer);
                        e.Handled = true;
                    };
                    resizeGrip.PointerMoved += (_, e) =>
                    {
                        if (!resizing) return;
                        var delta = e.GetCurrentPoint(lane).Position.X - resizeStartX;
                        var minWidth = Math.Max(8, timelineWidth / totalDays);
                        var nextWidth = Math.Clamp(originalWidth + delta, minWidth, timelineWidth - left);
                        bar.Width = nextWidth;
                        Canvas.SetLeft(resizeGrip, left + nextWidth - 5);
                        e.Handled = true;
                    };
                    resizeGrip.PointerReleased += async (_, e) =>
                    {
                        if (!resizing) return;
                        resizeGrip.ReleasePointerCaptures();
                        resizing = false;
                        var deltaDays = (int)Math.Round((bar.Width - originalWidth) / timelineWidth * totalDays);
                        if (deltaDays == 0) { bar.Width = originalWidth; Canvas.SetLeft(resizeGrip, left + originalWidth - 5); return; }
                        var proposedEnd = originalEnd.AddDays(deltaDays);
                        if (proposedEnd < originalStart) proposedEnd = originalStart;
                        var newEndLocal = proposedEnd.ToDateTime(TimeOnly.FromTimeSpan(task.EndsAt?.LocalDateTime.TimeOfDay ?? task.StartsAt?.LocalDateTime.TimeOfDay ?? TimeSpan.Zero));
                        var offset = task.EndsAt?.Offset ?? task.StartsAt?.Offset ?? DateTimeOffset.Now.Offset;
                        var newEnd = new DateTimeOffset(newEndLocal, offset);
                        var taskById = tasks.ToDictionary(x => x.Id);
                        var dependencyDepth = new Dictionary<Guid, int>();
                        var dependencyQueue = new Queue<Guid>();
                        foreach (var dependentId in _projectTaskDependencies
                            .Where(d => d.PrerequisiteTaskId == task.Id && taskById.ContainsKey(d.ProjectTaskId))
                            .Select(d => d.ProjectTaskId).Distinct())
                        {
                            dependencyDepth[dependentId] = 1;
                            dependencyQueue.Enqueue(dependentId);
                        }
                        while (dependencyQueue.Count > 0)
                        {
                            var currentId = dependencyQueue.Dequeue();
                            var nextDepth = dependencyDepth[currentId] + 1;
                            foreach (var nextId in _projectTaskDependencies
                                .Where(d => d.PrerequisiteTaskId == currentId && taskById.ContainsKey(d.ProjectTaskId))
                                .Select(d => d.ProjectTaskId).Distinct())
                            {
                                if (nextId == task.Id || dependencyDepth.ContainsKey(nextId)) continue;
                                dependencyDepth[nextId] = nextDepth;
                                dependencyQueue.Enqueue(nextId);
                            }
                        }
                        var affectedTasks = dependencyDepth
                            .Where(x => taskById.ContainsKey(x.Key))
                            .Select(x => (Task: taskById[x.Key], Depth: x.Value))
                            .OrderBy(x => x.Depth)
                            .ThenBy(x => x.Task.StartsAt)
                            .ToArray();
                        var directConflicts = affectedTasks
                            .Where(x => x.Depth == 1 && x.Task.StartsAt is not null && x.Task.StartsAt.Value.LocalDateTime < newEndLocal)
                            .Select(x => x.Task).ToArray();
                        var impactText = affectedTasks.Length == 0
                            ? "У задачи нет последующих задач по цепочке зависимостей."
                            : "Цепочка зависимостей (даты последующих задач автоматически не меняются):\n" +
                                string.Join("\n", affectedTasks.Select(x => $"{new string(' ', Math.Min(x.Depth - 1, 4) * 2)}• {x.Task.Title} · {(x.Depth == 1 ? "прямая" : $"уровень {x.Depth}")}"));
                        var conflictText = directConflicts.Length == 0
                            ? "Прямого конфликта по датам начала нет."
                            : "\nВНИМАНИЕ: новая дата завершения позже начала прямых зависимых задач: " +
                                string.Join(", ", directConflicts.Select(t => t.Title)) + ".";
                        var preview = new ContentDialog
                        {
                            XamlRoot = Content.XamlRoot,
                            Title = "Изменить длительность задачи?",
                            Content = $"{task.Title}\n\nЗавершение: {originalEnd:dd.MM.yyyy} → {proposedEnd:dd.MM.yyyy}\nНовая длительность: {Math.Max(1, proposedEnd.DayNumber - originalStart.DayNumber + 1)} дн.\n\n{impactText}{conflictText}\n\nПеренос зависимых задач не выполняется автоматически.",
                            PrimaryButtonText = "Применить",
                            CloseButtonText = "Отмена",
                            DefaultButton = ContentDialogButton.Close
                        };
                        if (await ShowLocalizedDialogAsync(preview) != ContentDialogResult.Primary)
                        {
                            bar.Width = originalWidth;
                            Canvas.SetLeft(resizeGrip, left + originalWidth - 5);
                            return;
                        }
                        try
                        {
                            await _store.UpdateAsync(task.Id, new UpdateTaskRequest(EndsAt: newEnd));
                            await SaveTimelineChangeAsync(task, task.StartsAt, newEnd, task.DueAt);
                            await RefreshProjectWorkspaceAsync();
                            if (_selectedProject is not null) await LoadCanvasAsync(_selectedProject.Id);
                        }
                        catch (Exception ex)
                        {
                            bar.Width = originalWidth;
                            Canvas.SetLeft(resizeGrip, left + originalWidth - 5);
                            await ShowMessageAsync("Не удалось изменить длительность: " + ex.Message);
                        }
                        e.Handled = true;
                    };
                }
                else if (due is not null)
                {
                    var marker = new Border
                    {
                        Width = 12, Height = 18, CornerRadius = new CornerRadius(4),
                        Background = new SolidColorBrush(taskColor)
                    };
                    Canvas.SetLeft(marker, Math.Max(0, Position(due.Value) - 6));
                    Canvas.SetTop(marker, 7);
                    lane.Children.Add(marker);
                }

                if (due is not null && (start is not null || end is not null))
                {
                    var deadline = new Ellipse
                    {
                        Width = 9, Height = 9,
                        Fill = new SolidColorBrush(ThemeColorFromArgb(255, 224, 177, 116)),
                        Stroke = new SolidColorBrush(ThemeColorFromArgb(255, 16, 30, 42)),
                        StrokeThickness = 1
                    };
                    Canvas.SetLeft(deadline, Math.Max(0, Position(due.Value) - 4.5));
                    Canvas.SetTop(deadline, 11);
                    lane.Children.Add(deadline);
                }
            });
        }

        if (stages.Count == 0 && scheduledTasks.Count == 0)
            ProjectTimelineRows.Children.Add(new TextBlock
            {
                Text = "Добавь этапы или задачи со сроками, чтобы заполнить временную шкалу.",
                FontSize = 10,
                Foreground = new SolidColorBrush(ThemeColorFromArgb(255, 129, 153, 169)),
                Margin = new Thickness(0, 6, 0, 6)
            });
    }


}
