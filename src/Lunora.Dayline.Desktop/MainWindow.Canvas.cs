using System.Text.Json;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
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
{    private sealed record CanvasReferenceOption(Guid Id, string FileName)

    {

        public override string ToString() => FileName;

    }



    private async Task LoadCanvasAsync(Guid projectId)

    {

        await _canvasLoadLock.WaitAsync();

        try

        {
            await EnsureCanvasHistoryLoadedAsync(projectId);
            UpdateCanvasHistoryButtons();

            ProjectCanvas.Children.Clear();

            _canvasNodeViews.Clear();

            _canvasNodes = await _canvasStore.GetForProjectAsync(projectId);

            _canvasConnections = await _canvasConnectionStore.GetForProjectAsync(projectId);
            var projectTasksForLinks = (await _store.GetAllAsync()).Where(x => string.Equals(x.Project, _selectedProject?.Name, StringComparison.OrdinalIgnoreCase)).ToList();
            _canvasTaskLookup = projectTasksForLinks.ToDictionary(x => x.Id);
            _projectStagesForCanvas = await _projectStageStore.GetForProjectAsync(projectId);
            var projectTaskIds = projectTasksForLinks.Select(x => x.Id).ToHashSet();
            _projectTaskDependencies = (await _taskDependencyStore.GetAllAsync()).Where(x => projectTaskIds.Contains(x.ProjectTaskId) && projectTaskIds.Contains(x.PrerequisiteTaskId)).ToList();

            var refs = await _referenceStore.GetForProjectAsync(projectId);
            var collapsedGroups = _canvasNodes.Where(x => x.Kind == "group" && x.IsCollapsed).Select(x => x.Id).ToHashSet();
            foreach (var node in _canvasNodes)
                if (node.GroupId is null || !collapsedGroups.Contains(node.GroupId.Value))
                    AddCanvasNodeVisual(node, refs);
            DrawCanvasConnections();

            var contentRight = _canvasNodes.Count == 0 ? 1400 : _canvasNodes.Max(node =>
                node.X + (_canvasNodeViews.TryGetValue(node.Id, out var view) ? Math.Max(view.ActualWidth, view.Width) : 300));
            var contentBottom = _canvasNodes.Count == 0 ? 820 : _canvasNodes.Max(node =>
                node.Y + (_canvasNodeViews.TryGetValue(node.Id, out var view) ? Math.Max(view.ActualHeight, 170) : 170));
            ProjectCanvas.Width = Math.Max(900, contentRight + 80);
            ProjectCanvas.Height = Math.Max(600, contentBottom + 80);
            _selectedCanvasNodes.RemoveWhere(id => !_canvasNodes.Any(n => n.Id == id));
            foreach (var selectedId in _selectedCanvasNodes) SetCanvasNodeSelected(selectedId, true);
            ApplyCanvasNodeFilters();
            BuildMiniMap();
            UpdateCanvasSelectionSummary();

        }

        finally

        {

            _canvasLoadLock.Release();
            if (_languageInitialized) ApplyLanguageToVisualTree();

        }

    }



    private void AddCanvasNodeVisual(AtlasCanvasNode node, IReadOnlyList<ProjectReference> refs)

    {

        var isReference = node.Kind == "reference";
        var isGroup = node.Kind == "group";
        var isTask = node.Kind == "task";
        var canvasTaskItem = node.TaskId is Guid taskId && _canvasTaskLookup.TryGetValue(taskId, out var foundTask) ? foundTask : null;
        var accent = node.Color switch
        {
            "blue" => ThemeColorFromArgb(255, 75, 135, 184),
            "green" => ThemeColorFromArgb(255, 75, 145, 119),
            "amber" => ThemeColorFromArgb(255, 174, 139, 77),
            "red" => ThemeColorFromArgb(255, 166, 88, 96),
            "silver" => ThemeColorFromArgb(255, 135, 154, 168),
            _ => ThemeColorFromArgb(255, isReference ? (byte)65 : (byte)54, isReference ? (byte)103 : (byte)83, isReference ? (byte)132 : (byte)105)
        };

        var border = new Border

        {

            Width = isGroup ? 300 : 260,

            MinHeight = isGroup ? 150 : 126,

            Background = new SolidColorBrush(ThemeColorFromArgb(255, isReference ? (byte)27 : (byte)28, isReference ? (byte)48 : (byte)43, isReference ? (byte)65 : (byte)57)),

            BorderBrush = new SolidColorBrush(accent),

            BorderThickness = new Thickness(1),

            CornerRadius = new CornerRadius(12),

            Padding = new Thickness(12),

            Tag = node.Id

        };

        var stack = new StackPanel { Spacing = 8 };

        var header = new Border

        {

            Background = new SolidColorBrush(ThemeColorFromArgb(255, 31, 51, 67)),

            CornerRadius = new CornerRadius(7),

            Padding = new Thickness(7, 5, 7, 5),

            Child = new TextBlock

            {

                Text = node.IsLocked ? "🔒  ЗАКРЕПЛЕНО" : isTask ? "✓  ЗАДАЧА · ПЕРЕТАСКИВАЙ" : isReference ? "↗  РЕФЕРЕНС · ПЕРЕТАСКИВАЙ" : isGroup ? "▦  ГРУППА · ПЕРЕТАСКИВАЙ" : "✦  ЗАМЕТКА · ПЕРЕТАСКИВАЙ",

                FontSize = 9,

                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,

                Foreground = new SolidColorBrush(ThemeColorFromArgb(255, 159, 197, 223))

            }

        };

        header.PointerPressed += CanvasNode_PointerPressed;

        header.PointerMoved += CanvasNode_PointerMoved;

        header.PointerReleased += CanvasNode_PointerReleased;

        header.PointerCanceled += CanvasNode_PointerCanceled;

        header.PointerCaptureLost += CanvasNode_PointerCaptureLost;

        stack.Children.Add(header);

        if (isGroup)
        {
            var members = _canvasNodes.Where(x => x.GroupId == node.Id).ToList();
            stack.Children.Add(new TextBlock
            {
                Text = node.Title,
                FontSize = 15,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = new SolidColorBrush(ThemeColorFromArgb(255, 237, 243, 247)),
                TextWrapping = TextWrapping.Wrap
            });
            stack.Children.Add(new TextBlock
            {
                Text = $"{members.Count} элементов в группе",
                FontSize = 10,
                Foreground = new SolidColorBrush(ThemeColorFromArgb(255, 159, 181, 195))
            });
            var collapse = new Button
            {
                Content = node.IsCollapsed ? "Развернуть" : "Свернуть",
                Tag = node.Id,
                HorizontalAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(9, 5, 9, 5)
            };
            collapse.Click += ToggleCanvasGroup_Click;
            stack.Children.Add(collapse);
        }
        else if (isTask)
        {
            if (canvasTaskItem is null)
                stack.Children.Add(new TextBlock { Text = "Связанная задача больше не найдена в проекте.", FontSize = 11, Foreground = new SolidColorBrush(ThemeColorFromArgb(255, 190, 160, 150)), TextWrapping = TextWrapping.Wrap });
            else
            {
                stack.Children.Add(new TextBlock { Text = canvasTaskItem.Title, FontSize = 15, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = new SolidColorBrush(ThemeColorFromArgb(255, 237, 243, 247)), TextWrapping = TextWrapping.Wrap, MaxLines = 3 });
                var statusColor = canvasTaskItem.Status switch
                {
                    TaskState.Completed => ThemeColorFromArgb(255, 105, 177, 145),
                    TaskState.InProgress => ThemeColorFromArgb(255, 104, 174, 218),
                    TaskState.Cancelled => ThemeColorFromArgb(255, 145, 145, 150),
                    _ => ThemeColorFromArgb(255, 181, 190, 202)
                };
                stack.Children.Add(new TextBlock { Text = $"{canvasTaskItem.StatusLabel}  ·  {canvasTaskItem.PriorityLabel}", FontSize = 10, Foreground = new SolidColorBrush(statusColor), TextWrapping = TextWrapping.Wrap });
                if (canvasTaskItem.StartsAt is not null || canvasTaskItem.EndsAt is not null)
                {
                    var periodStart = canvasTaskItem.StartsAt?.ToLocalTime().ToString("dd.MM.yyyy HH:mm") ?? "не задано";
                    var periodEnd = canvasTaskItem.EndsAt?.ToLocalTime().ToString("dd.MM.yyyy HH:mm") ?? "не задано";
                    stack.Children.Add(new TextBlock { Text = $"Период: {periodStart} — {periodEnd}", FontSize = 10, Foreground = new SolidColorBrush(ThemeColorFromArgb(255, 159, 181, 195)), TextWrapping = TextWrapping.Wrap });
                }
                else stack.Children.Add(new TextBlock { Text = "Период не запланирован", FontSize = 10, Foreground = new SolidColorBrush(ThemeColorFromArgb(255, 125, 145, 160)) });
                if (canvasTaskItem.DueAt is not null)
                {
                    var overdue = canvasTaskItem.Status is not TaskState.Completed and not TaskState.Cancelled && canvasTaskItem.DueAt < DateTimeOffset.Now;
                    stack.Children.Add(new TextBlock { Text = $"Срок: {canvasTaskItem.DueAt.Value.ToLocalTime():dd.MM.yyyy HH:mm}" + (overdue ? " · ПРОСРОЧЕНО" : ""), FontSize = 10, Foreground = new SolidColorBrush(overdue ? ThemeColorFromArgb(255, 224, 139, 128) : ThemeColorFromArgb(255, 159, 181, 195)), TextWrapping = TextWrapping.Wrap });
                }
                else stack.Children.Add(new TextBlock { Text = "Срок не задан", FontSize = 10, Foreground = new SolidColorBrush(ThemeColorFromArgb(255, 125, 145, 160)) });
                var stageName = canvasTaskItem.StageId is Guid stageId ? _projectStagesForCanvas.FirstOrDefault(x => x.Id == stageId)?.Name : null;
                if (!string.IsNullOrWhiteSpace(stageName)) stack.Children.Add(new TextBlock { Text = "Этап: " + stageName, FontSize = 10, Foreground = new SolidColorBrush(ThemeColorFromArgb(255, 159, 181, 195)), TextWrapping = TextWrapping.Wrap });
                if (!string.IsNullOrWhiteSpace(canvasTaskItem.Notes)) stack.Children.Add(new TextBlock { Text = canvasTaskItem.Notes, FontSize = 10, Foreground = new SolidColorBrush(ThemeColorFromArgb(255, 157, 175, 188)), TextWrapping = TextWrapping.Wrap, MaxLines = 4 });
            }
        }
        else if (isReference && node.ReferenceId is Guid refId)

        {

            var reference = refs.FirstOrDefault(x => x.Id == refId);

            if (reference is not null)

            {

                var label = new TextBlock

                {

                    Text = reference.FileName,

                    FontSize = 13,

                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,

                    Foreground = new SolidColorBrush(ThemeColorFromArgb(255, 231, 238, 243)),

                    TextWrapping = TextWrapping.Wrap,

                    MaxLines = 2

                };

                stack.Children.Add(label);

                if (new[] { ".png", ".jpg", ".jpeg", ".webp", ".bmp", ".gif" }.Contains(reference.Extension.ToLowerInvariant()))

                {

                    var stored = _referenceStore.GetStoredPath(reference);

                    if (File.Exists(stored))

                    {

                        var image = new Image { Source = new BitmapImage(new Uri(stored)), Height = 96, Stretch = Stretch.UniformToFill };

                        stack.Children.Add(new Border { Height = 96, CornerRadius = new CornerRadius(7), Child = image });

                    }

                }

                stack.Children.Add(new TextBlock

                {

                    Text = reference.Category,

                    FontSize = 10,

                    Foreground = new SolidColorBrush(ThemeColorFromArgb(255, 159, 197, 223))

                });

            }

        }

        else

        {

            stack.Children.Add(new TextBlock

            {

                Text = node.Title,

                FontSize = 14,

                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,

                Foreground = new SolidColorBrush(ThemeColorFromArgb(255, 237, 243, 247)),

                TextWrapping = TextWrapping.Wrap,

                MaxLines = 2

            });
            if (node.TaskId is Guid linkedTaskId && _canvasTaskLookup.TryGetValue(linkedTaskId, out var linkedTask))
                stack.Children.Add(new TextBlock { Text = $"ЗАДАЧА · {linkedTask.StatusLabel} · {linkedTask.PriorityLabel}", FontSize = 10, Foreground = new SolidColorBrush(ThemeColorFromArgb(255, 125, 190, 166)), TextWrapping = TextWrapping.Wrap });

            if (!string.IsNullOrWhiteSpace(node.Body))

                stack.Children.Add(new TextBlock

                {

                    Text = node.Body,

                    FontSize = 11,

                    Foreground = new SolidColorBrush(ThemeColorFromArgb(255, 157, 175, 188)),

                    TextWrapping = TextWrapping.Wrap,

                    MaxLines = 5

                });

        }
        var actions = new StackPanel { Orientation = Orientation.Vertical, HorizontalAlignment = HorizontalAlignment.Stretch, Spacing = 5 };
        var taskActions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Stretch, Spacing = 5 };
        var editActions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Stretch, Spacing = 5 };
        var edit = new Button { Content = isTask ? "Открыть задачу" : "Изменить", Tag = isTask && node.TaskId is Guid linkedId ? linkedId : node.Id, Padding = new Thickness(8, 4, 8, 4), MinHeight = 28, FontSize = 10 };

        edit.Click += isTask ? EditTask_Click : EditCanvasNode_Click;
        edit.PointerPressed += (_, e) => e.Handled = true;
        if (!isGroup && !isReference && !isTask)
        {
            var createTask = new Button { Content = node.TaskId is null ? "＋ Задача" : "↻ Задача", Tag = node.Id, Padding = new Thickness(8, 4, 8, 4), MinHeight = 28, FontSize = 10 };
            createTask.Click += CreateTaskFromCanvasNode_Click;
            var linkTask = new Button { Content = "↗ Связать", Tag = node.Id, Padding = new Thickness(8, 4, 8, 4), MinHeight = 28, FontSize = 10 };
            linkTask.Click += LinkExistingTaskToCanvasNode_Click;
            taskActions.Children.Add(createTask); taskActions.Children.Add(linkTask);
        }

        var duplicate = new Button { Content = "Дублировать", Tag = node.Id, Padding = new Thickness(8, 4, 8, 4), MinHeight = 28, FontSize = 10 };
        duplicate.Click += DuplicateCanvasNode_Click;
        var remove = new Button

        {

            Content = "Удалить", Tag = node.Id, Padding = new Thickness(8, 4, 8, 4),

            MinHeight = 28, FontSize = 10,

            Background = new SolidColorBrush(ThemeColorFromArgb(255, 48, 35, 42)),

            BorderBrush = new SolidColorBrush(ThemeColorFromArgb(255, 101, 64, 74)),

            Foreground = new SolidColorBrush(ThemeColorFromArgb(255, 232, 184, 190))

        };

        remove.Click += DeleteCanvasNode_Click;

        editActions.Children.Add(edit);
        editActions.Children.Add(duplicate);
        editActions.Children.Add(remove);
        if (taskActions.Children.Count > 0) actions.Children.Add(taskActions);
        actions.Children.Add(editActions);

        stack.Children.Add(actions);

        border.Child = stack;

        ProjectCanvas.Children.Add(border);

        Canvas.SetLeft(border, node.X);

        Canvas.SetTop(border, node.Y);

        _canvasNodeViews[node.Id] = border;

    }





    private sealed record CanvasNodeOption(Guid Id, string Title)

    {

        public override string ToString() => Title;

    }



    private void DrawCanvasConnections()
    {
        foreach (var visual in ProjectCanvas.Children
            .Where(x => Equals((x as FrameworkElement)?.Tag, "CanvasConnectionVisual") || Equals((x as FrameworkElement)?.Tag, "TaskDependencyVisual")).ToList())
            ProjectCanvas.Children.Remove(visual);

        var collapsedGroups = _canvasNodes
            .Where(x => x.Kind == "group" && x.IsCollapsed)
            .Select(x => x.Id).ToHashSet();

        foreach (var connection in _canvasConnections)
        {
            if (!_canvasNodeViews.TryGetValue(connection.FromNodeId, out var fromCard) ||
                !_canvasNodeViews.TryGetValue(connection.ToNodeId, out var toCard))
                continue;

            var fromRect = new Windows.Foundation.Rect(
                Canvas.GetLeft(fromCard), Canvas.GetTop(fromCard),
                Math.Max(180, fromCard.ActualWidth), Math.Max(90, fromCard.ActualHeight));
            var toRect = new Windows.Foundation.Rect(
                Canvas.GetLeft(toCard), Canvas.GetTop(toCard),
                Math.Max(180, toCard.ActualWidth), Math.Max(90, toCard.ActualHeight));
            var fromCenter = new Windows.Foundation.Point(fromRect.X + fromRect.Width / 2, fromRect.Y + fromRect.Height / 2);
            var toCenter = new Windows.Foundation.Point(toRect.X + toRect.Width / 2, toRect.Y + toRect.Height / 2);

            Windows.Foundation.Point start;
            Windows.Foundation.Point end;
            var dx = toCenter.X - fromCenter.X;
            var dy = toCenter.Y - fromCenter.Y;
            if (Math.Abs(dx) >= Math.Abs(dy))
            {
                start = new Windows.Foundation.Point(dx >= 0 ? fromRect.Right : fromRect.Left, fromCenter.Y);
                end = new Windows.Foundation.Point(dx >= 0 ? toRect.Left : toRect.Right, toCenter.Y);
            }
            else
            {
                start = new Windows.Foundation.Point(fromCenter.X, dy >= 0 ? fromRect.Bottom : fromRect.Top);
                end = new Windows.Foundation.Point(toCenter.X, dy >= 0 ? toRect.Top : toRect.Bottom);
            }

            var horizontalFirst = Math.Abs(end.X - start.X) >= Math.Abs(end.Y - start.Y);
            var points = new PointCollection { start };
            if (horizontalFirst)
            {
                var midX = (start.X + end.X) / 2;
                points.Add(new Windows.Foundation.Point(midX, start.Y));
                points.Add(new Windows.Foundation.Point(midX, end.Y));
            }
            else
            {
                var midY = (start.Y + end.Y) / 2;
                points.Add(new Windows.Foundation.Point(start.X, midY));
                points.Add(new Windows.Foundation.Point(end.X, midY));
            }
            points.Add(end);

            var route = new Polyline
            {
                Tag = "CanvasConnectionVisual",
                Points = points,
                Stroke = new SolidColorBrush(ThemeColorFromArgb(220, 111, 169, 205)),
                StrokeThickness = 2.2,
                IsHitTestVisible = false
            };
            ProjectCanvas.Children.Insert(0, route);

            var previous = points[points.Count - 2];
            var angle = Math.Atan2(end.Y - previous.Y, end.X - previous.X);
            const double arrowLength = 11;
            const double arrowWidth = 5;
            var backX = end.X - Math.Cos(angle) * arrowLength;
            var backY = end.Y - Math.Sin(angle) * arrowLength;
            var arrow = new Polygon
            {
                Tag = "CanvasConnectionVisual",
                Points = new PointCollection
                {
                    end,
                    new Windows.Foundation.Point(backX - Math.Sin(angle) * arrowWidth, backY + Math.Cos(angle) * arrowWidth),
                    new Windows.Foundation.Point(backX + Math.Sin(angle) * arrowWidth, backY - Math.Cos(angle) * arrowWidth)
                },
                Fill = new SolidColorBrush(ThemeColorFromArgb(235, 137, 190, 220)),
                IsHitTestVisible = false
            };
            ProjectCanvas.Children.Insert(0, arrow);

            if (!string.IsNullOrWhiteSpace(connection.Label))
            {
                var label = new Border
                {
                    Tag = "CanvasConnectionVisual",
                    Background = new SolidColorBrush(ThemeColorFromArgb(248, 20, 35, 48)),
                    BorderBrush = new SolidColorBrush(ThemeColorFromArgb(230, 70, 111, 139)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(7, 3, 5, 3),
                    IsHitTestVisible = true
                };
                var labelContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                labelContent.Children.Add(new TextBlock
                {
                    Text = connection.Label,
                    FontSize = 10,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(ThemeColorFromArgb(255, 190, 218, 237)),
                    TextWrapping = TextWrapping.Wrap,
                    MaxWidth = 190,
                    VerticalAlignment = VerticalAlignment.Center
                });
                var editConnection = new Button
                {
                    Content = "✎",
                    Tag = connection.Id,
                    Padding = new Thickness(3, 0, 3, 0),
                    MinWidth = 20,
                    MinHeight = 20,
                    FontSize = 11,
                    Background = new SolidColorBrush(ThemeColorFromArgb(255, 31, 51, 67)),
                    BorderBrush = new SolidColorBrush(ThemeColorFromArgb(255, 70, 111, 139)),
                    Foreground = new SolidColorBrush(ThemeColorFromArgb(255, 190, 218, 237))
                };
                editConnection.Click += EditCanvasConnection_Click;
                labelContent.Children.Add(editConnection);                var removeConnection = new Button
                {
                    Content = "×",
                    Tag = connection.Id,
                    Padding = new Thickness(3, 0, 3, 0),
                    MinWidth = 20,
                    MinHeight = 20,
                    FontSize = 12,
                    Background = new SolidColorBrush(ThemeColorFromArgb(255, 48, 35, 42)),
                    BorderBrush = new SolidColorBrush(ThemeColorFromArgb(255, 101, 64, 74)),
                    Foreground = new SolidColorBrush(ThemeColorFromArgb(255, 232, 184, 190))
                };
                removeConnection.Click += DeleteCanvasConnection_Click;
                labelContent.Children.Add(removeConnection);
                label.Child = labelContent;
                ProjectCanvas.Children.Add(label);
                Canvas.SetLeft(label, (start.X + end.X) / 2 - 75);
                Canvas.SetTop(label, (start.Y + end.Y) / 2 - 14);
            }
        }
        // Task dependency arrows are rendered separately from ordinary canvas links.
        foreach (var dependency in _projectTaskDependencies)
        {
            var fromNode = _canvasNodes.FirstOrDefault(n => n.TaskId == dependency.PrerequisiteTaskId);
            var toNode = _canvasNodes.FirstOrDefault(n => n.TaskId == dependency.ProjectTaskId);
            if (fromNode is null || toNode is null ||
                !_canvasNodeViews.TryGetValue(fromNode.Id, out var fromCard) ||
                !_canvasNodeViews.TryGetValue(toNode.Id, out var toCard)) continue;
            var start = new Windows.Foundation.Point(Canvas.GetLeft(fromCard) + Math.Max(180, fromCard.ActualWidth), Canvas.GetTop(fromCard) + Math.Max(45, fromCard.ActualHeight / 2));
            var end = new Windows.Foundation.Point(Canvas.GetLeft(toCard), Canvas.GetTop(toCard) + Math.Max(45, toCard.ActualHeight / 2));
            var route = new Polyline
            {
                Tag = "TaskDependencyVisual",
                Points = new PointCollection { start, new Windows.Foundation.Point((start.X + end.X) / 2, start.Y), new Windows.Foundation.Point((start.X + end.X) / 2, end.Y), end },
                Stroke = new SolidColorBrush(ThemeColorFromArgb(230, 218, 164, 103)),
                StrokeThickness = 2.8,
                IsHitTestVisible = false
            };
            ProjectCanvas.Children.Insert(0, route);
        }

    }


    private async void EditCanvasConnection_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedProject is null || sender is not Button button || !Guid.TryParse(button.Tag?.ToString(), out var connectionId)) return;
        var connection = _canvasConnections.FirstOrDefault(x => x.Id == connectionId);
        if (connection is null) return;
        var input = new TextBox { Text = connection.Label, PlaceholderText = "Подпись связи", MinWidth = 340, AcceptsReturn = false };
        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = "Изменить подпись связи",
            Content = input,
            PrimaryButtonText = "Сохранить",
            CloseButtonText = "Отмена",
            DefaultButton = ContentDialogButton.Primary
        };
        if (await ShowLocalizedDialogAsync(dialog) != ContentDialogResult.Primary) return;
        await RecordCanvasHistoryAsync();
        await _canvasConnectionStore.UpdateLabelAsync(_selectedProject.Id, connectionId, input.Text);
        await LoadCanvasAsync(_selectedProject.Id);
        DaylineResponse.Text = L("Подпись связи обновлена.");
    }
    private async void DeleteCanvasConnection_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedProject is null || sender is not Button button || !Guid.TryParse(button.Tag?.ToString(), out var connectionId)) return;
        await RecordCanvasHistoryAsync();
        await _canvasConnectionStore.DeleteAsync(_selectedProject.Id, connectionId);
        await LoadCanvasAsync(_selectedProject.Id);
        DaylineResponse.Text = L("Связь удалена. Её можно восстановить через Ctrl+Z.");
    }
    private async void AddCanvasConnection_Click(object sender, RoutedEventArgs e)

    {

        if (_selectedProject is null) return;

        var nodes = await _canvasStore.GetForProjectAsync(_selectedProject.Id);

        if (nodes.Count < 2)

        {

            DaylineResponse.Text = L("Для связи нужны хотя бы два блока на полотне.");

            return;

        }



        var options = nodes.Select(x => new CanvasNodeOption(x.Id, x.Title)).ToList();

        var fromPicker = new ComboBox { ItemsSource = options, SelectedIndex = 0, MinWidth = 340 };

        var toPicker = new ComboBox { ItemsSource = options, SelectedIndex = 1, MinWidth = 340 };

        var label = new TextBox { PlaceholderText = "Подпись связи (необязательно)", MinWidth = 340 };

        var content = new StackPanel { Spacing = 9 };

        content.Children.Add(new TextBlock { Text = "От какого блока" });

        content.Children.Add(fromPicker);

        content.Children.Add(new TextBlock { Text = "К какому блоку" });

        content.Children.Add(toPicker);

        content.Children.Add(new TextBlock { Text = "Подпись" });

        content.Children.Add(label);

        var dialog = new ContentDialog

        {

            XamlRoot = Content.XamlRoot, Title = "Новая связь между блоками", Content = content,

            PrimaryButtonText = "Создать связь", CloseButtonText = "Отмена", DefaultButton = ContentDialogButton.Primary

        };

        if (await ShowLocalizedDialogAsync(dialog) != ContentDialogResult.Primary ||

            fromPicker.SelectedItem is not CanvasNodeOption from ||

            toPicker.SelectedItem is not CanvasNodeOption to) return;

        if (from.Id == to.Id)

        {

            DaylineResponse.Text = L("Нельзя соединить блок с самим собой.");

            return;

        }

        try

        {

            await RecordCanvasHistoryAsync();
        await _canvasConnectionStore.CreateAsync(new CreateCanvasConnectionRequest(_selectedProject.Id, from.Id, to.Id, label.Text));

            await LoadCanvasAsync(_selectedProject.Id);

        }

        catch (ArgumentException ex) { DaylineResponse.Text = ex.Message; }

    }



    private async void AddCanvasTask_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedProject is null) return;
        var tasks = (await _store.GetAllAsync())
            .Where(x => string.Equals(x.Project, _selectedProject.Name, StringComparison.OrdinalIgnoreCase) && x.Status != TaskState.Cancelled)
            .OrderBy(x => x.Status == TaskState.Completed).ThenBy(x => x.DueAt ?? DateTimeOffset.MaxValue).ThenByDescending(x => x.Priority).ToList();
        var alreadyOnCanvas = _canvasNodes.Where(x => x.Kind == "task" && x.TaskId is not null).Select(x => x.TaskId!.Value).ToHashSet();
        var available = tasks.Where(x => !alreadyOnCanvas.Contains(x.Id)).ToList();
        if (available.Count == 0)
        {
            await ShowCanvasMessageAsync(tasks.Count == 0 ? "В проекте пока нет задач для добавления на полотно." : "Все задачи проекта уже размещены на полотне.");
            return;
        }
        var picker = new ComboBox { MinWidth = 390, ItemsSource = available.Select(x => new CanvasTaskOption(x.Id, $"{x.Title} · {x.StatusLabel} · {x.PriorityLabel}")).ToList(), DisplayMemberPath = "Label", SelectedIndex = 0 };
        var dialog = new ContentDialog { XamlRoot = Content.XamlRoot, Title = "Добавить задачу на полотно", Content = picker, PrimaryButtonText = "Добавить", CloseButtonText = "Отмена", DefaultButton = ContentDialogButton.Primary };
        if (await ShowLocalizedDialogAsync(dialog) != ContentDialogResult.Primary || picker.SelectedItem is not CanvasTaskOption option) return;
        var task = available.First(x => x.Id == option.Id);
        var offset = 32 + (_canvasNodes.Count % 7) * 34;
        await RecordCanvasHistoryAsync();
        var node = await _canvasStore.CreateAsync(new CreateCanvasNodeRequest(_selectedProject.Id, "task", task.Title, task.Notes, X: offset, Y: offset));
        await _canvasStore.UpdateAsync(_selectedProject.Id, node.Id, new UpdateCanvasNodeRequest(TaskId: task.Id, SetTask: true));
        await LoadCanvasAsync(_selectedProject.Id);
        DaylineResponse.Text = $"Задача «{task.Title}» добавлена на полотно.";
    }

    private async void AddCanvasGroup_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedProject is null) return;
        var title = new TextBox { PlaceholderText = "Например, Исследование или Дизайн", MinWidth = 340 };
        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = "Новая группа",
            Content = title,
            PrimaryButtonText = "Создать",
            CloseButtonText = "Отмена",
            DefaultButton = ContentDialogButton.Primary
        };
        if (await ShowLocalizedDialogAsync(dialog) != ContentDialogResult.Primary || string.IsNullOrWhiteSpace(title.Text)) return;
        var nodes = await _canvasStore.GetForProjectAsync(_selectedProject.Id);
        var offset = 36 + (nodes.Count % 5) * 42;

        await RecordCanvasHistoryAsync();
        await _canvasStore.CreateAsync(new CreateCanvasNodeRequest(_selectedProject.Id, "group", title.Text.Trim(), "Группа карточек", X: offset, Y: offset));
        await LoadCanvasAsync(_selectedProject.Id);
    }

    private async void ToggleCanvasGroup_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedProject is null || sender is not Button button || !Guid.TryParse(button.Tag?.ToString(), out var id)) return;
        var group = _canvasNodes.FirstOrDefault(x => x.Id == id && x.Kind == "group");
        if (group is null) return;

        await RecordCanvasHistoryAsync();
        await _canvasStore.UpdateAsync(_selectedProject.Id, id, new UpdateCanvasNodeRequest(IsCollapsed: !group.IsCollapsed));
        await LoadCanvasAsync(_selectedProject.Id);
    }

    private async void AddCanvasNote_Click(object sender, RoutedEventArgs e)

    {

        if (_selectedProject is null) return;

        var title = new TextBox { PlaceholderText = "Например, Главная идея", MinWidth = 340 };

        var body = new TextBox { PlaceholderText = "Описание, мысли, требования или решения", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 100 };

        var content = new StackPanel { Spacing = 9 };

        content.Children.Add(new TextBlock { Text = "Заголовок" });

        content.Children.Add(title);

        content.Children.Add(new TextBlock { Text = "Содержание" });

        content.Children.Add(body);

        var dialog = new ContentDialog

        {

            XamlRoot = Content.XamlRoot, Title = "Новая заметка на полотне", Content = content,

            PrimaryButtonText = "Добавить", CloseButtonText = "Отмена", DefaultButton = ContentDialogButton.Primary

        };

        if (await ShowLocalizedDialogAsync(dialog) != ContentDialogResult.Primary || string.IsNullOrWhiteSpace(title.Text)) return;

        var nodes = await _canvasStore.GetForProjectAsync(_selectedProject.Id);

        var offset = 24 + (nodes.Count % 5) * 34;

        await RecordCanvasHistoryAsync();
        await _canvasStore.CreateAsync(new CreateCanvasNodeRequest(_selectedProject.Id, "note", title.Text, body.Text, X: offset, Y: offset));

        await LoadCanvasAsync(_selectedProject.Id);

    }



    private async void AddCanvasReference_Click(object sender, RoutedEventArgs e)

    {

        if (_selectedProject is null) return;

        var refs = await _referenceStore.GetForProjectAsync(_selectedProject.Id);

        if (refs.Count == 0)

        {

            DaylineResponse.Text = L("Сначала прикрепи файлы в библиотеку референсов проекта.");

            return;

        }

        var picker = new ComboBox { ItemsSource = refs.Select(x => new CanvasReferenceOption(x.Id, x.FileName)).ToList(), MinWidth = 340, SelectedIndex = 0 };

        var content = new StackPanel { Spacing = 9 };

        content.Children.Add(new TextBlock { Text = "Выбери материал из библиотеки проекта" });

        content.Children.Add(picker);

        var dialog = new ContentDialog

        {

            XamlRoot = Content.XamlRoot, Title = "Добавить референс на полотно", Content = content,

            PrimaryButtonText = "Добавить", CloseButtonText = "Отмена", DefaultButton = ContentDialogButton.Primary

        };

        if (await ShowLocalizedDialogAsync(dialog) != ContentDialogResult.Primary || picker.SelectedItem is not CanvasReferenceOption option) return;

        var reference = refs.First(x => x.Id == option.Id);

        var nodes = await _canvasStore.GetForProjectAsync(_selectedProject.Id);

        var offset = 30 + (nodes.Count % 5) * 38;

        await RecordCanvasHistoryAsync();
        await _canvasStore.CreateAsync(new CreateCanvasNodeRequest(

            _selectedProject.Id, "reference", reference.FileName, reference.Category, reference.Id, offset, offset));

        await LoadCanvasAsync(_selectedProject.Id);

    }



    private async void EditCanvasNode_Click(object sender, RoutedEventArgs e)

    {

        if (_selectedProject is null || sender is not Button button || !Guid.TryParse(button.Tag?.ToString(), out var id)) return;

        var node = (await _canvasStore.GetForProjectAsync(_selectedProject.Id)).FirstOrDefault(x => x.Id == id);

        if (node is null) return;

        var title = new TextBox { Text = node.Title, MinWidth = 340 };

        var body = new TextBox { Text = node.Body ?? "", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 100 };

        var content = new StackPanel { Spacing = 9 };
        var groups = _canvasNodes.Where(x => x.Kind == "group" && x.Id != node.Id).ToList();
        var groupPicker = new ComboBox
        {
            MinWidth = 340,
            ItemsSource = new[] { "Без группы" }.Concat(groups.Select(x => x.Title)).ToList(),
            SelectedIndex = node.GroupId is Guid currentGroup ? Math.Max(0, groups.FindIndex(x => x.Id == currentGroup) + 1) : 0
        };
        content.Children.Add(new TextBlock { Text = "Группа" });
        content.Children.Add(groupPicker);
        var colorOptions = new[] { "По умолчанию", "Синий", "Зелёный", "Янтарный", "Красный", "Серебристый" };
        var colorValues = new string?[] { null, "blue", "green", "amber", "red", "silver" };
        var colorPicker = new ComboBox { MinWidth = 340, ItemsSource = colorOptions, SelectedIndex = Math.Max(0, Array.IndexOf(colorValues, node.Color)) };
        content.Children.Add(new TextBlock { Text = "Цветовая метка" });
        content.Children.Add(colorPicker);

        content.Children.Add(new TextBlock { Text = "Заголовок" });

        content.Children.Add(title);

        content.Children.Add(new TextBlock { Text = "Описание" });

        content.Children.Add(body);

        var dialog = new ContentDialog

        {

            XamlRoot = Content.XamlRoot, Title = "Изменить блок", Content = content,

            PrimaryButtonText = "Сохранить", CloseButtonText = "Отмена", DefaultButton = ContentDialogButton.Primary

        };

        if (await ShowLocalizedDialogAsync(dialog) != ContentDialogResult.Primary || string.IsNullOrWhiteSpace(title.Text)) return;

        Guid? groupId = groupPicker.SelectedIndex > 0 ? groups[groupPicker.SelectedIndex - 1].Id : null;
        var selectedColor = colorValues[Math.Clamp(colorPicker.SelectedIndex, 0, colorValues.Length - 1)];
        await RecordCanvasHistoryAsync();
        await _canvasStore.UpdateAsync(_selectedProject.Id, id, new UpdateCanvasNodeRequest(
            title.Text, body.Text, GroupId: groupId, SetGroup: true, Color: selectedColor, SetColor: true));

        await LoadCanvasAsync(_selectedProject.Id);

    }



    private async void CreateTaskFromCanvasNode_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedProject is null || sender is not Button button || !Guid.TryParse(button.Tag?.ToString(), out var id)) return;
        var node = _canvasNodes.FirstOrDefault(x => x.Id == id); if (node is null) return;
        DaylineTask task;
        if (node.TaskId is Guid existingId && _canvasTaskLookup.TryGetValue(existingId, out var existing))
        {
            var confirm = new ContentDialog { XamlRoot = Content.XamlRoot, Title = "Обновить связанную задачу?", Content = $"Задача «{existing.Title}» уже связана с этой заметкой. Обновить её название и описание из заметки?", PrimaryButtonText = "Обновить", CloseButtonText = "Отмена" };
            if (await ShowLocalizedDialogAsync(confirm) != ContentDialogResult.Primary) return;
            task = (await _store.UpdateAsync(existing.Id, new UpdateTaskRequest(Title: node.Title, Notes: node.Body)))!;
        }
        else task = await _store.CreateAsync(new CreateTaskRequest(node.Title, node.Body, Project: _selectedProject.Name));
        await _canvasStore.UpdateAsync(_selectedProject.Id, node.Id, new UpdateCanvasNodeRequest(TaskId: task.Id, SetTask: true));
        await LoadCanvasAsync(_selectedProject.Id); DaylineResponse.Text = $"Заметка связана с задачей «{task.Title}». Статус: {task.StatusLabel}.";
    }

    private async void LinkExistingTaskToCanvasNode_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedProject is null || sender is not Button button || !Guid.TryParse(button.Tag?.ToString(), out var id)) return;
        var node = _canvasNodes.FirstOrDefault(x => x.Id == id); if (node is null) return;
        var tasks = (await _store.GetAllAsync()).Where(x => x.Status is not TaskState.Completed and not TaskState.Cancelled).OrderByDescending(x => x.Priority).ThenBy(x => x.DueAt).ToList();
        if (tasks.Count == 0) { await ShowCanvasMessageAsync("Нет активных задач для привязки. Сначала создай задачу или создай её из этой заметки."); return; }
        var picker = new ComboBox { MinWidth = 380, ItemsSource = tasks.Select(t => new CanvasTaskOption(t.Id, $"{t.Title} · {t.StatusLabel}")).ToList(), DisplayMemberPath = "Label", SelectedIndex = 0 };
        var dialog = new ContentDialog { XamlRoot = Content.XamlRoot, Title = "Связать с существующей задачей", Content = picker, PrimaryButtonText = "Связать", CloseButtonText = "Отмена", DefaultButton = ContentDialogButton.Primary };
        if (await ShowLocalizedDialogAsync(dialog) != ContentDialogResult.Primary || picker.SelectedItem is not CanvasTaskOption option) return;
        await _canvasStore.UpdateAsync(_selectedProject.Id, node.Id, new UpdateCanvasNodeRequest(TaskId: option.Id, SetTask: true));
        await LoadCanvasAsync(_selectedProject.Id); DaylineResponse.Text = $"Заметка «{node.Title}» связана с выбранной задачей.";
    }
    private async void DuplicateCanvasNode_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedProject is null || sender is not Button button || !Guid.TryParse(button.Tag?.ToString(), out var id)) return;
        var source = _canvasNodes.FirstOrDefault(x => x.Id == id);
        if (source is null) return;

        await RecordCanvasHistoryAsync();
        var duplicate = await _canvasStore.CreateAsync(new CreateCanvasNodeRequest(
            _selectedProject.Id,
            source.Kind,
            $"{source.Title} (копия)",
            source.Body,
            source.ReferenceId,
            source.X + 38,
            source.Y + 38));

        if (source.GroupId is not null || source.Color is not null)
        {
            await _canvasStore.UpdateAsync(_selectedProject.Id, duplicate.Id,
                new UpdateCanvasNodeRequest(GroupId: source.GroupId, SetGroup: true, Color: source.Color, SetColor: true));
        }

        await LoadCanvasAsync(_selectedProject.Id);
        DaylineResponse.Text = L("Копия добавлена рядом с оригиналом. Связи не дублировались.");
    }
    private async void DeleteCanvasNode_Click(object sender, RoutedEventArgs e)

    {

        if (_selectedProject is null || sender is not Button button || !Guid.TryParse(button.Tag?.ToString(), out var id)) return;

        var dialog = new ContentDialog

        {

            XamlRoot = Content.XamlRoot, Title = "Удалить блок?",

            Content = "Блок будет удалён с полотна. Исходный референс останется в библиотеке проекта.",

            PrimaryButtonText = "Удалить", CloseButtonText = "Отмена", DefaultButton = ContentDialogButton.Close

        };

        if (await ShowLocalizedDialogAsync(dialog) != ContentDialogResult.Primary) return;

        await RecordCanvasHistoryAsync();
        if (_canvasNodes.FirstOrDefault(n => n.Id == id)?.Kind == "group")
        {
            foreach (var member in _canvasNodes.Where(n => n.GroupId == id).ToList())
                await _canvasStore.UpdateAsync(_selectedProject.Id, member.Id, new UpdateCanvasNodeRequest(GroupId: null, SetGroup: true));
        }
        await _canvasStore.DeleteAsync(_selectedProject.Id, id);
        await _canvasConnectionStore.DeleteForNodeAsync(_selectedProject.Id, id);

        await LoadCanvasAsync(_selectedProject.Id);

    }



    private void CanvasSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        ApplyCanvasNodeFilters();
    }

    private void CanvasFilterBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        ApplyCanvasNodeFilters();
    }

    private void ApplyCanvasNodeFilters()
    {
        if (CanvasFilterBox is null || CanvasSearchBox is null) return;
        var query = CanvasSearchBox.Text?.Trim() ?? "";
        var filter = CanvasFilterBox.SelectedIndex;
        foreach (var node in _canvasNodes)
        {
            if (!_canvasNodeViews.TryGetValue(node.Id, out var view)) continue;
            var typeMatch = filter switch
            {
                1 => node.Kind == "task", 2 => node.Kind == "note",
                3 => node.Kind == "reference", 4 => node.Kind == "group", _ => true
            };
            var textMatch = string.IsNullOrWhiteSpace(query)
                || node.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
                || (node.Body?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false);
            view.Opacity = typeMatch && textMatch ? 1.0 : 0.16;
        }
    }

    private async void CanvasSearchResultNext_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(CanvasSearchBox.Text)) return;
        var query = CanvasSearchBox.Text.Trim();
        var filter = CanvasFilterBox.SelectedIndex;
        var matches = _canvasNodes.Where(node =>
        {
            var typeMatch = filter switch
            {
                1 => node.Kind == "task", 2 => node.Kind == "note",
                3 => node.Kind == "reference", 4 => node.Kind == "group", _ => true
            };
            return typeMatch && (node.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
                || (node.Body?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false))
                && _canvasNodeViews.ContainsKey(node.Id);
        }).ToList();
        if (matches.Count == 0)
        {
            DaylineResponse.Text = L("Совпадений на полотне не найдено.");
            return;
        }
        var picker = new ComboBox
        {
            MinWidth = 390, MaxWidth = 520,
            ItemsSource = matches.Select(node => new CanvasNodeOption(node.Id, $"{node.Title} · {CanvasNodeKindLabel(node.Kind)}")).ToList(),
            SelectedIndex = 0
        };
        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot, Title = $"Найдено блоков: {matches.Count}", Content = picker,
            PrimaryButtonText = "Перейти", CloseButtonText = "Отмена", DefaultButton = ContentDialogButton.Primary
        };
        if (await ShowLocalizedDialogAsync(dialog) != ContentDialogResult.Primary || picker.SelectedItem is not CanvasNodeOption option) return;
        FocusCanvasNode(option.Id);
    }

    private static string CanvasNodeKindLabel(string kind) => kind switch
    {
        "task" => "задача", "note" => "заметка", "reference" => "референс", "group" => "группа", _ => "блок"
    };

    private void FocusCanvasNode(Guid nodeId)
    {
        if (!_canvasNodeViews.TryGetValue(nodeId, out var card)) return;
        foreach (var id in _selectedCanvasNodes.ToList()) SetCanvasNodeSelected(id, false);
        _selectedCanvasNodes.Clear(); _selectedCanvasNodes.Add(nodeId);
        SetCanvasNodeSelected(nodeId, true);
        var zoom = Math.Max(0.1, CanvasScrollViewer.ZoomFactor);
        var targetX = (Canvas.GetLeft(card) + card.ActualWidth / 2) * zoom - CanvasScrollViewer.ViewportWidth / 2;
        var targetY = (Canvas.GetTop(card) + card.ActualHeight / 2) * zoom - CanvasScrollViewer.ViewportHeight / 2;
        CanvasScrollViewer.ChangeView(
            Math.Clamp(targetX, 0, Math.Max(0, ProjectCanvas.Width * zoom - CanvasScrollViewer.ViewportWidth)),
            Math.Clamp(targetY, 0, Math.Max(0, ProjectCanvas.Height * zoom - CanvasScrollViewer.ViewportHeight)), null, false);
        UpdateCanvasSelectionSummary();
    }
    private void MiniMapToggle_Click(object sender, RoutedEventArgs e)
    {
        MiniMapPanel.Visibility = Visibility.Collapsed;
        MiniMapRestoreButton.Visibility = Visibility.Visible;
    }

    private void MiniMapRestore_Click(object sender, RoutedEventArgs e)
    {
        MiniMapRestoreButton.Visibility = Visibility.Collapsed;
        MiniMapPanel.Visibility = Visibility.Visible;
        BuildMiniMap();
    }

    private void BuildMiniMap()
    {
        if (MiniMapCanvas is null) return;
        MiniMapCanvas.Children.Clear();
        var width = Math.Max(1, MiniMapCanvas.ActualWidth);
        var height = Math.Max(1, MiniMapCanvas.ActualHeight);
        if (width < 10 || height < 10)
        {
            MiniMapCanvas.Loaded -= MiniMapCanvas_Loaded;
            MiniMapCanvas.Loaded += MiniMapCanvas_Loaded;
            return;
        }

        _miniMapScale = Math.Min(width / Math.Max(1, ProjectCanvas.Width), height / Math.Max(1, ProjectCanvas.Height));
        foreach (var node in _canvasNodes)
        {
            if (node.GroupId is Guid gid && _canvasNodes.Any(g => g.Id == gid && g.IsCollapsed)) continue;
            var isGroup = node.Kind == "group";
            var shape = new Rectangle
            {
                Width = Math.Max(5, (isGroup ? 300 : 260) * _miniMapScale),
                Height = Math.Max(4, (isGroup ? 150 : 126) * _miniMapScale),
                RadiusX = 2,
                RadiusY = 2,
                Fill = new SolidColorBrush(node.Color switch
                {
                    "blue" => ThemeColorFromArgb(230, 75, 135, 184),
                    "green" => ThemeColorFromArgb(230, 75, 145, 119),
                    "amber" => ThemeColorFromArgb(230, 174, 139, 77),
                    "red" => ThemeColorFromArgb(230, 166, 88, 96),
                    "silver" => ThemeColorFromArgb(230, 135, 154, 168),
                    _ => ThemeColorFromArgb(220, 92, 119, 139)
                })
            };
            MiniMapCanvas.Children.Add(shape);
            Canvas.SetLeft(shape, node.X * _miniMapScale);
            Canvas.SetTop(shape, node.Y * _miniMapScale);
        }

        _miniMapViewport = new Rectangle
        {
            Stroke = new SolidColorBrush(ThemeColorFromArgb(255, 232, 241, 248)),
            StrokeThickness = 1.5,
            Fill = new SolidColorBrush(ThemeColorFromArgb(35, 180, 215, 240)),
            IsHitTestVisible = false
        };
        MiniMapCanvas.Children.Add(_miniMapViewport);
        UpdateMiniMapViewport();
    }

    private void MiniMapCanvas_Loaded(object sender, RoutedEventArgs e) => BuildMiniMap();

    private void UpdateMiniMapViewport()
    {
        if (_miniMapViewport is null || _miniMapScale <= 0) return;
        var zoom = Math.Max(0.1, CanvasScrollViewer.ZoomFactor);
        _miniMapViewport.Width = Math.Max(8, CanvasScrollViewer.ViewportWidth / zoom * _miniMapScale);
        _miniMapViewport.Height = Math.Max(8, CanvasScrollViewer.ViewportHeight / zoom * _miniMapScale);
        Canvas.SetLeft(_miniMapViewport, CanvasScrollViewer.HorizontalOffset / zoom * _miniMapScale);
        Canvas.SetTop(_miniMapViewport, CanvasScrollViewer.VerticalOffset / zoom * _miniMapScale);
    }

    private void CanvasScrollViewer_ViewChanged(object sender, ScrollViewerViewChangedEventArgs e)
        => UpdateMiniMapViewport();

    private void MiniMapCanvas_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_miniMapScale <= 0) return;
        var point = e.GetCurrentPoint(MiniMapCanvas).Position;
        var zoom = Math.Max(0.1, CanvasScrollViewer.ZoomFactor);
        var targetX = point.X / _miniMapScale * zoom - CanvasScrollViewer.ViewportWidth / 2;
        var targetY = point.Y / _miniMapScale * zoom - CanvasScrollViewer.ViewportHeight / 2;
        CanvasScrollViewer.ChangeView(
            Math.Clamp(targetX, 0, Math.Max(0, ProjectCanvas.Width * zoom - CanvasScrollViewer.ViewportWidth)),
            Math.Clamp(targetY, 0, Math.Max(0, ProjectCanvas.Height * zoom - CanvasScrollViewer.ViewportHeight)),
            null, false);
        e.Handled = true;
    }

    private void ProjectCanvas_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var properties = e.GetCurrentPoint(ProjectCanvas).Properties;
        if (properties.IsMiddleButtonPressed)
        {
            _canvasPanning = true; _canvasPanStart = e.GetCurrentPoint(CanvasScrollViewer).Position;
            _canvasPanStartHorizontal = CanvasScrollViewer.HorizontalOffset; _canvasPanStartVertical = CanvasScrollViewer.VerticalOffset;
            ProjectCanvas.CapturePointer(e.Pointer); e.Handled = true; return;
        }
        if (!properties.IsLeftButtonPressed) return;
        _marqueeSelecting = true;
        _marqueeAdditive = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        if (!_marqueeAdditive) ClearCanvasSelection();
        _marqueeStart = e.GetCurrentPoint(ProjectCanvas).Position;
        _marqueeVisual = new Rectangle { Fill = new SolidColorBrush(ThemeColorFromArgb(48, 105, 174, 218)), Stroke = new SolidColorBrush(ThemeColorFromArgb(220, 139, 202, 238)), StrokeThickness = 1.5, IsHitTestVisible = false };
        ProjectCanvas.Children.Add(_marqueeVisual); Canvas.SetLeft(_marqueeVisual, _marqueeStart.X); Canvas.SetTop(_marqueeVisual, _marqueeStart.Y);
        ProjectCanvas.CapturePointer(e.Pointer); e.Handled = true;
    }

    private void ProjectCanvas_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_marqueeSelecting && _marqueeVisual is not null)
        {
            var p = e.GetCurrentPoint(ProjectCanvas).Position;
            Canvas.SetLeft(_marqueeVisual, Math.Min(_marqueeStart.X, p.X)); Canvas.SetTop(_marqueeVisual, Math.Min(_marqueeStart.Y, p.Y));
            _marqueeVisual.Width = Math.Abs(p.X - _marqueeStart.X); _marqueeVisual.Height = Math.Abs(p.Y - _marqueeStart.Y);
            e.Handled = true; return;
        }
        if (!_canvasPanning) return;
        var point = e.GetCurrentPoint(CanvasScrollViewer).Position;
        var dx = point.X - _canvasPanStart.X; var dy = point.Y - _canvasPanStart.Y;
        CanvasScrollViewer.ChangeView(Math.Max(0, _canvasPanStartHorizontal - dx), Math.Max(0, _canvasPanStartVertical - dy), null, true);
        e.Handled = true;
    }

    private void ProjectCanvas_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_marqueeSelecting)
        {
            var p = e.GetCurrentPoint(ProjectCanvas).Position; _marqueeSelecting = false;
            if (_marqueeVisual is not null) ProjectCanvas.Children.Remove(_marqueeVisual); _marqueeVisual = null;
            ProjectCanvas.ReleasePointerCapture(e.Pointer);
            if (Math.Abs(p.X - _marqueeStart.X) + Math.Abs(p.Y - _marqueeStart.Y) > 5) ApplyMarqueeSelection(p);
            else UpdateCanvasSelectionSummary();
            e.Handled = true; return;
        }
        if (!_canvasPanning) return;
        ProjectCanvas.ReleasePointerCapture(e.Pointer); _canvasPanning = false; e.Handled = true;
    }
    private void ProjectCanvas_PointerCanceled(object sender, PointerRoutedEventArgs e)

    {

        _canvasPanning = false;

    }



    private void ProjectCanvas_PointerCaptureLost(object sender, PointerRoutedEventArgs e)

    {

        _canvasPanning = false;

    }



    private async Task ApplyCanvasPositionsAsync(Dictionary<Guid, (double X, double Y)> positions)
    {
        if (_selectedProject is null || positions.Count == 0) return;
        await RecordCanvasHistoryAsync();
        foreach (var pair in positions) await _canvasStore.UpdateAsync(_selectedProject.Id, pair.Key, new UpdateCanvasNodeRequest(X: pair.Value.X, Y: pair.Value.Y));
        await LoadCanvasAsync(_selectedProject.Id);
    }

    private async void CanvasAlignLeft_Click(object sender, RoutedEventArgs e)
    {
        var nodes = _canvasNodes.Where(n => _selectedCanvasNodes.Contains(n.Id) && !n.IsLocked && _canvasNodeViews.ContainsKey(n.Id)).ToList();
        if (nodes.Count < 2) { await ShowCanvasMessageAsync(nodes.Count == 1 ? "Для выравнивания выбери ещё один блок. Используй Ctrl+щелчок или рамку выделения." : "Сначала выдели минимум два незакреплённых блока на полотне."); return; }
        var x = nodes.Min(n => Canvas.GetLeft(_canvasNodeViews[n.Id]));
        await ApplyCanvasPositionsAsync(nodes.ToDictionary(n => n.Id, n => (x, Canvas.GetTop(_canvasNodeViews[n.Id]))));
    }
    private async void CanvasAlignTop_Click(object sender, RoutedEventArgs e)
    {
        var nodes = _canvasNodes.Where(n => _selectedCanvasNodes.Contains(n.Id) && !n.IsLocked && _canvasNodeViews.ContainsKey(n.Id)).ToList();
        if (nodes.Count < 2) { await ShowCanvasMessageAsync(nodes.Count == 1 ? "Для выравнивания выбери ещё один блок. Используй Ctrl+щелчок или рамку выделения." : "Сначала выдели минимум два незакреплённых блока на полотне."); return; }
        var y = nodes.Min(n => Canvas.GetTop(_canvasNodeViews[n.Id]));
        await ApplyCanvasPositionsAsync(nodes.ToDictionary(n => n.Id, n => (Canvas.GetLeft(_canvasNodeViews[n.Id]), y)));
    }
    private async void CanvasDistributeHorizontal_Click(object sender, RoutedEventArgs e)
    {
        var nodes = _canvasNodes.Where(n => _selectedCanvasNodes.Contains(n.Id) && !n.IsLocked && _canvasNodeViews.ContainsKey(n.Id)).OrderBy(n => Canvas.GetLeft(_canvasNodeViews[n.Id])).ToList();
        if (nodes.Count < 3) { await ShowCanvasMessageAsync("Для распределения выбери минимум три незакреплённых блока на полотне."); return; }
        var start = Canvas.GetLeft(_canvasNodeViews[nodes[0].Id]); var finish = Canvas.GetLeft(_canvasNodeViews[nodes[^1].Id]); var step = (finish - start) / (nodes.Count - 1);
        await ApplyCanvasPositionsAsync(nodes.Select((n,i) => new { n.Id, X=start+step*i, Y=Canvas.GetTop(_canvasNodeViews[n.Id]) }).ToDictionary(x=>x.Id,x=>(x.X,x.Y)));
    }
    private async void CanvasDistributeVertical_Click(object sender, RoutedEventArgs e)
    {
        var nodes = _canvasNodes.Where(n => _selectedCanvasNodes.Contains(n.Id) && !n.IsLocked && _canvasNodeViews.ContainsKey(n.Id)).OrderBy(n => Canvas.GetTop(_canvasNodeViews[n.Id])).ToList();
        if (nodes.Count < 3) { await ShowCanvasMessageAsync("Для распределения выбери минимум три незакреплённых блока на полотне."); return; }
        var start = Canvas.GetTop(_canvasNodeViews[nodes[0].Id]); var finish = Canvas.GetTop(_canvasNodeViews[nodes[^1].Id]); var step = (finish - start) / (nodes.Count - 1);
        await ApplyCanvasPositionsAsync(nodes.Select((n,i) => new { n.Id, X=Canvas.GetLeft(_canvasNodeViews[n.Id]), Y=start+step*i }).ToDictionary(x=>x.Id,x=>(x.X,x.Y)));
    }
    private async void CanvasToggleLock_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedProject is null) { await ShowCanvasMessageAsync("Сначала выбери проект."); return; }
        var nodes = _canvasNodes.Where(n => _selectedCanvasNodes.Contains(n.Id)).ToList();
        if (nodes.Count == 0) { await ShowCanvasMessageAsync("Сначала выдели один или несколько блоков, чтобы закрепить их или снять закрепление."); return; }
        var lockThem = nodes.Any(n => !n.IsLocked);
        await RecordCanvasHistoryAsync(); foreach (var node in nodes) await _canvasStore.UpdateAsync(_selectedProject.Id,node.Id,new UpdateCanvasNodeRequest(IsLocked:lockThem));
        await LoadCanvasAsync(_selectedProject.Id); DaylineResponse.Text = lockThem ? "Выделенные блоки закреплены." : "Закрепление снято.";
    }
    private async Task<Microsoft.Windows.Storage.Pickers.PickFileResult?> PickCanvasExportFileAsync(string extension, string suggestedName)
    {
        var windowId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(WindowNative.GetWindowHandle(this));
        var picker = new Microsoft.Windows.Storage.Pickers.FileSavePicker(windowId)
        {
            SuggestedStartLocation = Microsoft.Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary,
            SuggestedFileName = suggestedName,
            CommitButtonText = L("Сохранить")
        };
        var type = extension.TrimStart('.').ToUpperInvariant();
        picker.FileTypeChoices.Add(type + " file", new List<string> { "." + extension.TrimStart('.') });
        return await picker.PickSaveFileAsync();
    }
    private async void CanvasSaveSnapshot_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedProject is null) return;
        var name = new TextBox { Text = $"Снимок {DateTime.Now:dd.MM.yyyy HH:mm}", MinWidth = 340 };
        var dialog = new ContentDialog { XamlRoot = Content.XamlRoot, Title = "Сохранить снимок полотна", Content = name, PrimaryButtonText = "Сохранить", CloseButtonText = "Отмена", DefaultButton = ContentDialogButton.Primary };
        if (await ShowLocalizedDialogAsync(dialog) != ContentDialogResult.Primary || string.IsNullOrWhiteSpace(name.Text)) return;
        var nodes = await _canvasStore.GetForProjectAsync(_selectedProject.Id);
        var links = await _canvasConnectionStore.GetForProjectAsync(_selectedProject.Id);
        await _canvasSnapshotStore.CreateAsync(_selectedProject.Id, name.Text.Trim(), nodes, links);
        DaylineResponse.Text = $"Снимок «{name.Text.Trim()}» сохранён. Исходное полотно не изменено.";
    }

    private async void CanvasManageSnapshots_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedProject is null) return;
        var snapshots = (await _canvasSnapshotStore.GetForProjectAsync(_selectedProject.Id)).ToList();
        if (snapshots.Count == 0) { await ShowCanvasMessageAsync("Для этого проекта пока нет снимков."); return; }
        var picker = new ComboBox { MinWidth = 380, ItemsSource = snapshots, DisplayMemberPath = "Name", SelectedIndex = 0 };
        var date = new TextBlock { Foreground = new SolidColorBrush(ThemeColorFromArgb(255, 145, 169, 184)), Margin = new Thickness(0, 6, 0, 0) };
        picker.SelectionChanged += (_, _) => { if (picker.SelectedItem is AtlasCanvasSnapshot item) date.Text = $"{item.CreatedAt:dd.MM.yyyy HH:mm} · {item.Nodes.Count} блоков · {item.Connections.Count} связей"; };
        if (picker.SelectedItem is AtlasCanvasSnapshot initial) date.Text = $"{initial.CreatedAt:dd.MM.yyyy HH:mm} · {initial.Nodes.Count} блоков · {initial.Connections.Count} связей";
        var content = new StackPanel { Spacing = 6 }; content.Children.Add(picker); content.Children.Add(date);
        var dialog = new ContentDialog { XamlRoot = Content.XamlRoot, Title = "Снимки полотна", Content = content, PrimaryButtonText = "Восстановить", SecondaryButtonText = "Удалить снимок", CloseButtonText = "Закрыть", DefaultButton = ContentDialogButton.Primary };
        var result = await ShowLocalizedDialogAsync(dialog); if (picker.SelectedItem is not AtlasCanvasSnapshot selected) return;
        if (result == ContentDialogResult.Primary)
        {
            var confirm = new ContentDialog { XamlRoot = Content.XamlRoot, Title = "Восстановить снимок?", Content = "Текущее полотно будет заменено выбранным снимком. Перед восстановлением текущее состояние автоматически сохранится в Undo.", PrimaryButtonText = "Восстановить", CloseButtonText = "Отмена", DefaultButton = ContentDialogButton.Close };
            if (await ShowLocalizedDialogAsync(confirm) != ContentDialogResult.Primary) return;
            await RecordCanvasHistoryAsync();
            await _canvasStore.ReplaceForProjectAsync(_selectedProject.Id, selected.Nodes);
            await _canvasConnectionStore.ReplaceForProjectAsync(_selectedProject.Id, selected.Connections);
            await LoadCanvasAsync(_selectedProject.Id); CanvasFit_Click(sender, e);
            DaylineResponse.Text = $"Восстановлен снимок «{selected.Name}». Предыдущее состояние доступно через Ctrl+Z.";
        }
        else if (result == ContentDialogResult.Secondary)
        {
            var confirm = new ContentDialog { XamlRoot = Content.XamlRoot, Title = "Удалить снимок?", Content = $"«{selected.Name}» будет удалён без возможности восстановления.", PrimaryButtonText = "Удалить", CloseButtonText = "Отмена" };
            if (await ShowLocalizedDialogAsync(confirm) == ContentDialogResult.Primary) { await _canvasSnapshotStore.DeleteAsync(_selectedProject.Id, selected.Id); DaylineResponse.Text = L("Снимок удалён."); }
        }
    }

    private async Task<string> BuildCanvasSvgAsync()
    {
        if (_selectedProject is null) throw new InvalidOperationException("Проект не выбран.");
        var projectId = _selectedProject.Id;
        var nodes = (await _canvasStore.GetForProjectAsync(projectId)).ToList();
        var links = (await _canvasConnectionStore.GetForProjectAsync(projectId)).ToList();
        var dependencies = _projectTaskDependencies.ToList();
        const double nodeWidth = 260;
        const double nodeHeight = 150;
        var width = Math.Max(900, nodes.Count == 0 ? 900 : nodes.Max(n => n.X + (n.Kind == "group" ? 300 : nodeWidth)) + 70);
        var height = Math.Max(600, nodes.Count == 0 ? 600 : nodes.Max(n => n.Y + (n.Kind == "group" ? 190 : nodeHeight)) + 70);
        var activeTheme = (AppearanceThemePicker.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "moonlight";
        var activeMode = GetEffectiveAppearanceMode();
        var palette = activeMode == "light" ? AppearancePalettes[activeTheme].Light : AppearancePalettes[activeTheme].Dark;
        var escape = (string? value) => System.Security.SecurityElement.Escape(value ?? string.Empty) ?? string.Empty;
        var b = new StringBuilder();
        b.Append($"<svg xmlns='http://www.w3.org/2000/svg' width='{width}' height='{height}' viewBox='0 0 {width} {height}'>");
        b.Append("<defs>");
        b.Append($"<marker id='canvas-arrow' markerWidth='10' markerHeight='10' refX='8' refY='3' orient='auto' markerUnits='strokeWidth'><path d='M0,0 L0,6 L9,3 z' fill='{palette.Accent}'/></marker>");
        b.Append("<marker id='dependency-arrow' markerWidth='10' markerHeight='10' refX='8' refY='3' orient='auto' markerUnits='strokeWidth'><path d='M0,0 L0,6 L9,3 z' fill='#D9A46B'/></marker>");
        b.Append("</defs>");
        b.Append($"<rect width='100%' height='100%' fill='{palette.Background}'/>");

        foreach (var link in links)
        {
            var from = nodes.FirstOrDefault(n => n.Id == link.FromNodeId);
            var to = nodes.FirstOrDefault(n => n.Id == link.ToNodeId);
            if (from is null || to is null) continue;
            var fromW = from.Kind == "group" ? 300 : nodeWidth;
            var toW = to.Kind == "group" ? 300 : nodeWidth;
            var x1 = from.X + fromW;
            var y1 = from.Y + nodeHeight / 2;
            var x2 = to.X;
            var y2 = to.Y + nodeHeight / 2;
            var mid = (x1 + x2) / 2;
            b.Append($"<path d='M{x1},{y1} L{mid},{y1} L{mid},{y2} L{x2},{y2}' fill='none' stroke='{palette.Accent}' stroke-width='2' marker-end='url(#canvas-arrow)'/>");
            if (!string.IsNullOrWhiteSpace(link.Label))
                b.Append($"<text x='{mid}' y='{(y1 + y2) / 2 - 8}' fill='{palette.Secondary}' font-size='12' text-anchor='middle'>{escape(link.Label)}</text>");
        }

        var taskNodeById = nodes.Where(n => n.TaskId.HasValue).GroupBy(n => n.TaskId!.Value).ToDictionary(g => g.Key, g => g.First());
        foreach (var dependency in dependencies)
        {
            if (!taskNodeById.TryGetValue(dependency.PrerequisiteTaskId, out var from) ||
                !taskNodeById.TryGetValue(dependency.ProjectTaskId, out var to)) continue;
            var startX = from.X + nodeWidth;
            var startY = from.Y + nodeHeight / 2;
            var endX = to.X;
            var endY = to.Y + nodeHeight / 2;
            var mid = (startX + endX) / 2;
            b.Append($"<path d='M{startX},{startY} L{mid},{startY} L{mid},{endY} L{endX},{endY}' fill='none' stroke='#D9A46B' stroke-width='2.8' stroke-dasharray='7 4' marker-end='url(#dependency-arrow)'/>");
        }

        foreach (var node in nodes)
        {
            var color = node.Color switch
            {
                "green" => palette.Success,
                "amber" => palette.Warning,
                "red" => palette.Danger,
                "silver" => palette.Secondary,
                "blue" => palette.Accent,
                _ => palette.Accent
            };
            var w = node.Kind == "group" ? 300 : nodeWidth;
            var h = node.Kind == "group" ? 150 : nodeHeight;
            var kindLabel = node.Kind switch
            {
                "group" => "ГРУППА",
                "reference" => "РЕФЕРЕНС",
                "task" => "ЗАДАЧА",
                _ => "ЗАМЕТКА"
            };
            b.Append($"<g data-node-id='{node.Id}'>");
            b.Append($"<rect x='{node.X}' y='{node.Y}' width='{w}' height='{h}' rx='12' fill='{palette.SagePanel}' stroke='{color}' stroke-width='{(node.IsLocked ? 3 : 1.5)}'/>");
            b.Append($"<text x='{node.X + 14}' y='{node.Y + 25}' fill='{palette.Accent}' font-size='10'>{(node.IsLocked ? "ЗАКРЕПЛЕНО · " : string.Empty)}{kindLabel}</text>");
            b.Append($"<text x='{node.X + 14}' y='{node.Y + 54}' fill='{palette.Text}' font-size='15' font-weight='600'>{escape(node.Title)}</text>");
            if (!string.IsNullOrWhiteSpace(node.Body))
            {
                var body = node.Body.Length > 180 ? node.Body[..180] + "…" : node.Body;
                var lines = body.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').Take(4);
                var lineIndex = 0;
                foreach (var line in lines)
                {
                    b.Append($"<text x='{node.X + 14}' y='{node.Y + 80 + lineIndex * 15}' fill='{palette.Secondary}' font-size='11'>{escape(line)}</text>");
                    lineIndex++;
                }
            }
            b.Append("</g>");
        }
        b.Append("</svg>");
        return b.ToString();
    }

    private async void CanvasExportSvg_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedProject is null) { await ShowCanvasMessageAsync("Сначала выбери проект."); return; }
        try
        {
            var file = await PickCanvasExportFileAsync("svg", $"Lunora-Atlas-Canvas-{DateTime.Now:yyyyMMdd-HHmmss}");
            if (file is null) return;
            await File.WriteAllTextAsync(file.Path, await BuildCanvasSvgAsync(), new UTF8Encoding(false));
            await ShowCanvasMessageAsync($"SVG успешно сохранён:\n{file.Path}");
        }
        catch (Exception ex) { await ShowCanvasMessageAsync($"Ошибка экспорта SVG:\n{ex.Message}"); }
    }
    private async Task<(byte[] Pixels, int Width, int Height)> RenderCanvasPixelsAsync()
    {
        var bitmap = new RenderTargetBitmap(); await bitmap.RenderAsync(ProjectCanvas);
        var buffer = await bitmap.GetPixelsAsync(); var pixels = new byte[buffer.Length]; using (var reader = Windows.Storage.Streams.DataReader.FromBuffer(buffer)) reader.ReadBytes(pixels); return (pixels, bitmap.PixelWidth, bitmap.PixelHeight);
    }

    private async void CanvasExportPng_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedProject is null) return;
        try
        {
            var file = await PickCanvasExportFileAsync("png", $"Lunora-Atlas-Canvas-{DateTime.Now:yyyyMMdd-HHmmss}");
            if (file is null) return;
            var rendered = await RenderCanvasPixelsAsync();
            var storageFile = await Windows.Storage.StorageFile.GetFileFromPathAsync(file.Path);
            using var stream = await storageFile.OpenAsync(FileAccessMode.ReadWrite); var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
            encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, (uint)rendered.Width, (uint)rendered.Height, 96, 96, rendered.Pixels);
            await encoder.FlushAsync(); await ShowCanvasMessageAsync($"PNG успешно сохранён:\n{file.Path}");
        }
        catch (Exception ex) { await ShowCanvasMessageAsync($"Не удалось экспортировать PNG: {ex.Message}"); }
    }

    private async void CanvasExportPdf_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedProject is null) return;
        try
        {
            var file = await PickCanvasExportFileAsync("pdf", $"Lunora-Atlas-Canvas-{DateTime.Now:yyyyMMdd-HHmmss}");
            if (file is null) return;

            var rendered = await RenderCanvasPixelsAsync();
            const int tileWidth = 1122;
            const int tileHeight = 792;
            const int overlap = 24;
            var columns = Math.Max(1, (int)Math.Ceiling(Math.Max(1, rendered.Width - overlap) / (double)(tileWidth - overlap)));
            var rows = Math.Max(1, (int)Math.Ceiling(Math.Max(1, rendered.Height - overlap) / (double)(tileHeight - overlap)));
            var pageCount = checked(columns * rows);
            var pageData = new List<(int Width, int Height, byte[] Compressed)>();

            for (var row = 0; row < rows; row++)
            for (var column = 0; column < columns; column++)
            {
                var left = column * (tileWidth - overlap);
                var top = row * (tileHeight - overlap);
                var width = Math.Min(tileWidth, rendered.Width - left);
                var height = Math.Min(tileHeight, rendered.Height - top);
                var rgb = new byte[checked(width * height * 3)];
                for (var y = 0; y < height; y++)
                for (var x = 0; x < width; x++)
                {
                    var source = ((top + y) * rendered.Width + left + x) * 4;
                    var target = (y * width + x) * 3;
                    rgb[target] = rendered.Pixels[source + 2];
                    rgb[target + 1] = rendered.Pixels[source + 1];
                    rgb[target + 2] = rendered.Pixels[source];
                }
                using var compressedStream = new MemoryStream();
                using (var z = new System.IO.Compression.ZLibStream(compressedStream, System.IO.Compression.CompressionLevel.Optimal, true))
                    await z.WriteAsync(rgb);
                pageData.Add((width, height, compressedStream.ToArray()));
            }

            using var ms = new MemoryStream();
            void Write(string value) { var bytes = Encoding.ASCII.GetBytes(value); ms.Write(bytes); }
            Write("%PDF-1.4\n");
            var objectCount = 2 + pageCount * 3;
            var offsets = new long[objectCount + 1];
            offsets[1] = ms.Position; Write("1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
            offsets[2] = ms.Position;
            var kids = string.Join(" ", Enumerable.Range(0, pageCount).Select(i => $"{3 + i * 3} 0 R"));
            Write($"2 0 obj\n<< /Type /Pages /Kids [{kids}] /Count {pageCount} >>\nendobj\n");

            for (var i = 0; i < pageData.Count; i++)
            {
                var page = pageData[i];
                var pageObject = 3 + i * 3;
                var imageObject = pageObject + 1;
                var contentObject = pageObject + 2;
                var scale = Math.Min(780d / page.Width, 540d / page.Height);
                var drawW = page.Width * scale;
                var drawH = page.Height * scale;
                var x = (842 - drawW) / 2;
                var y = (595 - drawH) / 2;
                offsets[pageObject] = ms.Position;
                Write($"{pageObject} 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 842 595] /Resources << /XObject << /Im0 {imageObject} 0 R >> >> /Contents {contentObject} 0 R >>\nendobj\n");
                offsets[imageObject] = ms.Position;
                Write($"{imageObject} 0 obj\n<< /Type /XObject /Subtype /Image /Width {page.Width} /Height {page.Height} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /FlateDecode /Length {page.Compressed.Length} >>\nstream\n");
                ms.Write(page.Compressed); Write("\nendstream\nendobj\n");
                var drawing = Encoding.ASCII.GetBytes($"q {drawW.ToString(CultureInfo.InvariantCulture)} 0 0 {drawH.ToString(CultureInfo.InvariantCulture)} {x.ToString(CultureInfo.InvariantCulture)} {y.ToString(CultureInfo.InvariantCulture)} cm /Im0 Do Q");
                offsets[contentObject] = ms.Position;
                Write($"{contentObject} 0 obj\n<< /Length {drawing.Length} >>\nstream\n"); ms.Write(drawing); Write("\nendstream\nendobj\n");
            }

            var xref = ms.Position;
            Write($"xref\n0 {objectCount + 1}\n0000000000 65535 f \n");
            for (var i = 1; i <= objectCount; i++) Write(offsets[i].ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n");
            Write($"trailer\n<< /Size {objectCount + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF");
            await File.WriteAllBytesAsync(file.Path, ms.ToArray());
            await ShowCanvasMessageAsync($"PDF сохранён: {pageCount} стр.\n{file.Path}");
        }
        catch (Exception ex) { await ShowCanvasMessageAsync($"Не удалось экспортировать PDF: {ex.Message}"); }
    }
    private async void CanvasAutoArrange_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedProject is null || _canvasNodes.Count == 0) return;
        if (_canvasNodes.Any(n => n.IsLocked))
        {
            await ShowCanvasMessageAsync("На полотне есть закреплённые блоки. Сними закрепление перед автораскладкой, чтобы сохранить их положение.");
            return;
        }

        var updated = _canvasNodes.ToDictionary(x => x.Id, x => x);
        const double left = 36;
        const double top = 36;
        const double cardWidth = 260;
        const double cardGap = 110;
        const double groupGap = 170;
        const double groupHeaderGap = 190;

        var groups = _canvasNodes.Where(x => x.Kind == "group").ToList();
        var groupIds = groups.Select(x => x.Id).ToHashSet();
        var orderedGroups = new List<AtlasCanvasNode>();
        var visited = new HashSet<Guid>();

        // Follow the connection graph to order groups from process start to result.
        var nodeToGroup = _canvasNodes.Where(x => x.Kind != "group" && x.GroupId is not null)
            .ToDictionary(x => x.Id, x => x.GroupId!.Value);
        var outgoing = _canvasConnections
            .Where(x => nodeToGroup.ContainsKey(x.FromNodeId) && nodeToGroup.ContainsKey(x.ToNodeId))
            .GroupBy(x => nodeToGroup[x.FromNodeId])
            .ToDictionary(g => g.Key, g => g.Select(x => nodeToGroup[x.ToNodeId]).Distinct().ToList());

        var incoming = outgoing.Values.SelectMany(x => x).ToHashSet();
        var queue = new Queue<Guid>(groups.Where(g => !incoming.Contains(g.Id)).Select(g => g.Id));
        while (queue.Count > 0)
        {
            var id = queue.Dequeue();
            if (!visited.Add(id)) continue;
            var group = groups.FirstOrDefault(x => x.Id == id);
            if (group is not null) orderedGroups.Add(group);
            if (outgoing.TryGetValue(id, out var next))
                foreach (var target in next)
                    if (!visited.Contains(target)) queue.Enqueue(target);
        }
        foreach (var group in groups)
            if (visited.Add(group.Id)) orderedGroups.Add(group);

        var cursorX = left;
        foreach (var group in orderedGroups)
        {
            var members = _canvasNodes.Where(x => x.GroupId == group.Id).ToList();
            var connectedOrder = new List<AtlasCanvasNode>();
            var memberIds = members.Select(x => x.Id).ToHashSet();
            var memberOutgoing = _canvasConnections
                .Where(x => memberIds.Contains(x.FromNodeId) && memberIds.Contains(x.ToNodeId))
                .GroupBy(x => x.FromNodeId)
                .ToDictionary(g => g.Key, g => g.Select(x => x.ToNodeId).ToList());
            var memberIncoming = _canvasConnections.Where(x => memberIds.Contains(x.ToNodeId))
                .Select(x => x.ToNodeId).ToHashSet();
            var memberQueue = new Queue<Guid>(members.Where(x => !memberIncoming.Contains(x.Id)).Select(x => x.Id));
            var memberVisited = new HashSet<Guid>();
            while (memberQueue.Count > 0)
            {
                var id = memberQueue.Dequeue();
                if (!memberVisited.Add(id)) continue;
                var member = members.FirstOrDefault(x => x.Id == id);
                if (member is not null) connectedOrder.Add(member);
                if (memberOutgoing.TryGetValue(id, out var next))
                    foreach (var target in next)
                        if (!memberVisited.Contains(target)) memberQueue.Enqueue(target);
            }
            foreach (var member in members)
                if (memberVisited.Add(member.Id)) connectedOrder.Add(member);

            updated[group.Id] = group with { X = cursorX, Y = top };
            for (var i = 0; i < connectedOrder.Count; i++)
            {
                var member = connectedOrder[i];
                updated[member.Id] = member with
                {
                    X = cursorX + i * (cardWidth + cardGap),
                    Y = top + groupHeaderGap
                };
            }

            var memberCount = Math.Max(1, connectedOrder.Count);
            cursorX += memberCount * cardWidth + Math.Max(0, memberCount - 1) * cardGap + groupGap;
        }

        // Ungrouped cards are placed after the grouped workflow, never on top of it.
        var standalone = _canvasNodes.Where(x => x.Kind != "group" && x.GroupId is null).ToList();
        for (var i = 0; i < standalone.Count; i++)
        {
            var node = standalone[i];
            updated[node.Id] = node with
            {
                X = left + i * (cardWidth + cardGap),
                Y = top + 430
            };
        }

        await RecordCanvasHistoryAsync();

        foreach (var node in _canvasNodes)
        {
            var arranged = updated[node.Id];
            await _canvasStore.UpdateAsync(_selectedProject.Id, node.Id,
                new UpdateCanvasNodeRequest(X: arranged.X, Y: arranged.Y));
        }

        await LoadCanvasAsync(_selectedProject.Id);
        CanvasFit_Click(sender, e);
        DaylineResponse.Text = L("Полотно выстроено по направлению связей: слева направо. Стрелки и подписи получили свободное пространство.");
    }


    private void CanvasFit_Click(object sender, RoutedEventArgs e)

    {

        if (_canvasNodes.Count == 0)

        {

            CanvasZoomReset_Click(sender, e);

            return;

        }



        var minX = _canvasNodes.Min(node => node.X);

        var minY = _canvasNodes.Min(node => node.Y);

        var maxX = _canvasNodes.Max(node =>

            node.X + (_canvasNodeViews.TryGetValue(node.Id, out var view) ? view.ActualWidth : 260));

        var maxY = _canvasNodes.Max(node =>

            node.Y + (_canvasNodeViews.TryGetValue(node.Id, out var view) ? Math.Max(view.ActualHeight, 150) : 150));



        var contentWidth = Math.Max(1, maxX - minX + 48);

        var contentHeight = Math.Max(1, maxY - minY + 48);

        var viewportWidth = Math.Max(320, CanvasScrollViewer.ViewportWidth);

        var viewportHeight = Math.Max(240, CanvasScrollViewer.ViewportHeight);

        var zoom = (float)Math.Clamp(

            Math.Min(viewportWidth / contentWidth, viewportHeight / contentHeight),

            0.5,

            2.5);



        var horizontal = Math.Max(0, minX * zoom - 16);

        var vertical = Math.Max(0, minY * zoom - 16);

        CanvasScrollViewer.ChangeView(horizontal, vertical, zoom, true);

        CanvasZoomReset.Content = $"{Math.Round(zoom * 100)}%";

    }



    private void CanvasZoomIn_Click(object sender, RoutedEventArgs e)

    {

        var next = Math.Clamp(CanvasScrollViewer.ZoomFactor + 0.15f, 0.5f, 2.5f);

        CanvasScrollViewer.ChangeView(null, null, next, true);

        CanvasZoomReset.Content = $"{Math.Round(next * 100)}%";

    }



    private void CanvasZoomOut_Click(object sender, RoutedEventArgs e)

    {

        var next = Math.Clamp(CanvasScrollViewer.ZoomFactor - 0.15f, 0.5f, 2.5f);

        CanvasScrollViewer.ChangeView(null, null, next, true);

        CanvasZoomReset.Content = $"{Math.Round(next * 100)}%";

    }



    private void CanvasZoomReset_Click(object sender, RoutedEventArgs e)

    {

        CanvasScrollViewer.ChangeView(null, null, 1f, true);

        CanvasZoomReset.Content = "100%";

    }



    private void SetCanvasNodeSelected(Guid id, bool selected)
    {
        if (!_canvasNodeViews.TryGetValue(id, out var card)) return;
        var node = _canvasNodes.FirstOrDefault(x => x.Id == id);
        if (selected)
        {
            card.BorderBrush = new SolidColorBrush(ThemeColorFromArgb(255, 139, 202, 238));
            card.BorderThickness = new Thickness(2.5);
        }
        else
        {
            var accent = node?.Color switch
            {
                "blue" => ThemeColorFromArgb(255, 75, 135, 184),
                "green" => ThemeColorFromArgb(255, 75, 145, 119),
                "amber" => ThemeColorFromArgb(255, 174, 139, 77),
                "red" => ThemeColorFromArgb(255, 166, 88, 96),
                "silver" => ThemeColorFromArgb(255, 135, 154, 168),
                _ => ThemeColorFromArgb(255, 54, 83, 105)
            };
            card.BorderBrush = new SolidColorBrush(accent);
            card.BorderThickness = new Thickness(1);
        }
    }

    private void UpdateCanvasSelectionSummary()
    {
        CanvasSummary.Text = _selectedCanvasNodes.Count > 0 ? $"Выделено: {_selectedCanvasNodes.Count} · Ctrl+щелчок или рамка для выбора" : $"{_canvasNodes.Count} блоков · {_canvasConnections.Count} связей · Ctrl+щелчок или рамка для выбора";
        if (CanvasBulkColorButton is not null) CanvasBulkColorButton.IsEnabled = _selectedCanvasNodes.Count > 0;
        if (CanvasBulkGroupButton is not null) CanvasBulkGroupButton.IsEnabled = _selectedCanvasNodes.Count > 0;
        if (CanvasBulkDeleteButton is not null) CanvasBulkDeleteButton.IsEnabled = _selectedCanvasNodes.Count > 0;
        if (CanvasClearSelectionButton is not null) CanvasClearSelectionButton.IsEnabled = _selectedCanvasNodes.Count > 0;
    }

    private void ClearCanvasSelection()
    {
        foreach (var id in _selectedCanvasNodes.ToList()) SetCanvasNodeSelected(id, false);
        _selectedCanvasNodes.Clear();
        UpdateCanvasSelectionSummary();
    }

    private void ApplyMarqueeSelection(Windows.Foundation.Point end)
    {
        var left = Math.Min(_marqueeStart.X, end.X); var top = Math.Min(_marqueeStart.Y, end.Y);
        var right = Math.Max(_marqueeStart.X, end.X); var bottom = Math.Max(_marqueeStart.Y, end.Y);
        if (!_marqueeAdditive) ClearCanvasSelection();
        foreach (var node in _canvasNodes)
        {
            if (!_canvasNodeViews.TryGetValue(node.Id, out var view)) continue;
            var x = Canvas.GetLeft(view); var y = Canvas.GetTop(view);
            if (x < right && x + view.ActualWidth > left && y < bottom && y + view.ActualHeight > top)
            { _selectedCanvasNodes.Add(node.Id); SetCanvasNodeSelected(node.Id, true); }
        }
        UpdateCanvasSelectionSummary();
    }

    private void CanvasClearSelection_Click(object sender, RoutedEventArgs e) => ClearCanvasSelection();

    private async void CanvasBulkColor_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedProject is null || _selectedCanvasNodes.Count == 0) return;
        var picker = new ComboBox { MinWidth = 240, ItemsSource = new[] { "Синий", "Зелёный", "Янтарный", "Красный", "Серебристый", "Без цвета" }, SelectedIndex = 0 };
        var dialog = new ContentDialog { XamlRoot = Content.XamlRoot, Title = $"Цвет для {_selectedCanvasNodes.Count} блоков", Content = picker, PrimaryButtonText = "Применить", CloseButtonText = "Отмена", DefaultButton = ContentDialogButton.Primary };
        if (await ShowLocalizedDialogAsync(dialog) != ContentDialogResult.Primary) return;
        var color = picker.SelectedIndex switch { 0 => "blue", 1 => "green", 2 => "amber", 3 => "red", 4 => "silver", _ => null };
        await RecordCanvasHistoryAsync();
        foreach (var id in _selectedCanvasNodes.ToList()) await _canvasStore.UpdateAsync(_selectedProject.Id, id, new UpdateCanvasNodeRequest(Color: color, SetColor: true));
        await LoadCanvasAsync(_selectedProject.Id);
    }

    private async void CanvasBulkGroup_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedProject is null || _selectedCanvasNodes.Count == 0) return;
        var groups = _canvasNodes.Where(n => n.Kind == "group").ToList();
        if (groups.Count == 0) { await ShowCanvasMessageAsync("Сначала создай хотя бы одну группу на полотне."); return; }
        var options = new List<CanvasNodeOption> { new(Guid.Empty, "Без группы") };
        options.AddRange(groups.Select(g => new CanvasNodeOption(g.Id, g.Title)));
        var picker = new ComboBox { MinWidth = 280, ItemsSource = options, SelectedIndex = 0 };
        var dialog = new ContentDialog { XamlRoot = Content.XamlRoot, Title = "Переместить выделенные блоки в группу", Content = picker, PrimaryButtonText = "Применить", CloseButtonText = "Отмена", DefaultButton = ContentDialogButton.Primary };
        if (await ShowLocalizedDialogAsync(dialog) != ContentDialogResult.Primary || picker.SelectedItem is not CanvasNodeOption choice) return;
        var groupId = choice.Id == Guid.Empty ? (Guid?)null : choice.Id;
        var ids = _selectedCanvasNodes.Where(id => _canvasNodes.FirstOrDefault(n => n.Id == id)?.Kind != "group").ToList();
        await RecordCanvasHistoryAsync();
        foreach (var id in ids) await _canvasStore.UpdateAsync(_selectedProject.Id, id, new UpdateCanvasNodeRequest(GroupId: groupId, SetGroup: true));
        await LoadCanvasAsync(_selectedProject.Id);
    }

    private async void CanvasBulkDelete_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedProject is null || _selectedCanvasNodes.Count == 0) return;
        var ids = _selectedCanvasNodes.ToList();
        var dialog = new ContentDialog { XamlRoot = Content.XamlRoot, Title = "Удалить выделенные блоки?", Content = $"Будет удалено блоков: {ids.Count}. Связи с ними тоже будут удалены. Это действие можно отменить через Ctrl+Z.", PrimaryButtonText = "Удалить", CloseButtonText = "Отмена", DefaultButton = ContentDialogButton.Close };
        if (await ShowLocalizedDialogAsync(dialog) != ContentDialogResult.Primary) return;
        await RecordCanvasHistoryAsync();
        foreach (var id in ids)
        {
            if (_canvasNodes.FirstOrDefault(n => n.Id == id)?.Kind == "group")
                foreach (var member in _canvasNodes.Where(n => n.GroupId == id).ToList()) await _canvasStore.UpdateAsync(_selectedProject.Id, member.Id, new UpdateCanvasNodeRequest(GroupId: null, SetGroup: true));
            await _canvasConnectionStore.DeleteForNodeAsync(_selectedProject.Id, id);
            await _canvasStore.DeleteAsync(_selectedProject.Id, id);
        }
        _selectedCanvasNodes.Clear();
        await LoadCanvasAsync(_selectedProject.Id);
    }

    private async Task ShowCanvasMessageAsync(string message)
    {
        var dialog = new ContentDialog { XamlRoot = Content.XamlRoot, Title = "Полотно проекта", Content = message, CloseButtonText = "Понятно" };
        await ShowLocalizedDialogAsync(dialog);
    }
    private void CanvasNode_PointerPressed(object sender, PointerRoutedEventArgs e)

    {

        if (_selectedProject is null || sender is not FrameworkElement header ||
            header.Parent is not StackPanel stack || stack.Parent is not Border card || card.Tag is not Guid id) return;

        var ctrl = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        if (ctrl)
        {
            if (_selectedCanvasNodes.Remove(id)) SetCanvasNodeSelected(id, false);
            else { _selectedCanvasNodes.Add(id); SetCanvasNodeSelected(id, true); }
            UpdateCanvasSelectionSummary();
            e.Handled = true;
            return;
        }
        var draggedNode = _canvasNodes.FirstOrDefault(x => x.Id == id);
        if (draggedNode?.IsLocked == true) { UpdateCanvasSelectionSummary(); e.Handled = true; return; }

        if (!_selectedCanvasNodes.Contains(id))
        {
            ClearCanvasSelection();
            _selectedCanvasNodes.Add(id);
            SetCanvasNodeSelected(id, true);
        }

        _dragNodeId = id;
        _canvasDragMoved = false;
        _dragStart = e.GetCurrentPoint(ProjectCanvas).Position;
        _dragOriginX = Canvas.GetLeft(card);
        _dragOriginY = Canvas.GetTop(card);
        _groupDragOrigins.Clear();

        var movingIds = new HashSet<Guid>(_selectedCanvasNodes.Where(selectedId => _canvasNodes.FirstOrDefault(n => n.Id == selectedId)?.IsLocked != true));
        foreach (var selectedId in _selectedCanvasNodes.ToList())
        {
            var selectedNode = _canvasNodes.FirstOrDefault(x => x.Id == selectedId);
            if (selectedNode?.Kind == "group")
                foreach (var member in _canvasNodes.Where(x => x.GroupId == selectedId && !x.IsLocked)) movingIds.Add(member.Id);
        }
        movingIds.Remove(id);
        foreach (var movingId in movingIds)
            if (_canvasNodeViews.TryGetValue(movingId, out var movingView))
                _groupDragOrigins[movingId] = (Canvas.GetLeft(movingView), Canvas.GetTop(movingView));

        header.CapturePointer(e.Pointer);
        e.Handled = true;

    }



    private void CanvasNode_PointerMoved(object sender, PointerRoutedEventArgs e)

    {

        if (_dragNodeId is null || sender is not FrameworkElement header ||

            header.Parent is not StackPanel stack || stack.Parent is not Border card) return;

        var point = e.GetCurrentPoint(ProjectCanvas).Position;

        var dx = point.X - _dragStart.X;

        var dy = point.Y - _dragStart.Y;

        if (Math.Abs(dx) + Math.Abs(dy) > 3) _canvasDragMoved = true;

        if (!_canvasDragMoved) return;

        var x = Math.Clamp(_dragOriginX + dx, 0, Math.Max(0, ProjectCanvas.Width - card.Width));

        var y = Math.Clamp(_dragOriginY + dy, 0, Math.Max(0, ProjectCanvas.Height - card.ActualHeight));

        Canvas.SetLeft(card, x);

        Canvas.SetTop(card, y);

        foreach (var origin in _groupDragOrigins)
        {
            if (!_canvasNodeViews.TryGetValue(origin.Key, out var memberView)) continue;
            Canvas.SetLeft(memberView, Math.Max(0, origin.Value.X + dx));
            Canvas.SetTop(memberView, Math.Max(0, origin.Value.Y + dy));
        }
        // Keep connectors and labels attached to the live card positions while dragging.
        DrawCanvasConnections();
        UpdateMiniMapViewport();

        e.Handled = true;

    }



    private async void CanvasNode_PointerReleased(object sender, PointerRoutedEventArgs e)

    {

        if (_dragNodeId is not Guid id) return;

        if (sender is UIElement element) element.ReleasePointerCapture(e.Pointer);

        if (_selectedProject is not null && _canvasNodeViews.TryGetValue(id, out var card))

        {

            if (_canvasDragMoved) await RecordCanvasHistoryAsync();
            await _canvasStore.UpdateAsync(_selectedProject.Id, id,
                new UpdateCanvasNodeRequest(X: Canvas.GetLeft(card), Y: Canvas.GetTop(card)));

            foreach (var memberId in _groupDragOrigins.Keys.ToList())
            {
                if (!_canvasNodeViews.TryGetValue(memberId, out var memberView)) continue;
                await _canvasStore.UpdateAsync(_selectedProject.Id, memberId,
                    new UpdateCanvasNodeRequest(X: Canvas.GetLeft(memberView), Y: Canvas.GetTop(memberView)));
            }
        }

        _groupDragOrigins.Clear();
        _dragNodeId = null;

        e.Handled = true;

    }



    private void CanvasNode_PointerCanceled(object sender, PointerRoutedEventArgs e) { _groupDragOrigins.Clear(); _dragNodeId = null; }

    private void CanvasNode_PointerCaptureLost(object sender, PointerRoutedEventArgs e) { _groupDragOrigins.Clear(); _dragNodeId = null; }





    private async Task EnsureCanvasHistoryLoadedAsync(Guid projectId)
    {
        if (!_canvasHistoryLoaded.Add(projectId)) return;
        var undo = new Stack<CanvasHistoryState>();
        var redo = new Stack<CanvasHistoryState>();
        var path = GetCanvasHistoryPath(projectId);
        if (File.Exists(path))
        {
            try
            {
                await using var stream = File.OpenRead(path);
                var document = await JsonSerializer.DeserializeAsync<CanvasHistoryDocument>(stream, CanvasHistoryJsonOptions);
                if (document is not null)
                {
                    foreach (var state in (document.Undo ?? []).Where(x => x.ProjectId == projectId).Take(100).Reverse()) undo.Push(state);
                    foreach (var state in (document.Redo ?? []).Where(x => x.ProjectId == projectId).Take(100).Reverse()) redo.Push(state);
                }
            }
            catch (Exception ex) when (ex is IOException or JsonException)
            {
                _canvasHistoryLoaded.Remove(projectId);
                DaylineResponse.Text = $"История полотна не загружена, исходный файл сохранён: {ex.Message}";
                return;
            }
        }
        _canvasUndoByProject[projectId] = undo;
        _canvasRedoByProject[projectId] = redo;
    }

    private async Task SaveCanvasHistoryAsync(Guid projectId)
    {
        if (!_canvasUndoByProject.TryGetValue(projectId, out var undo) || !_canvasRedoByProject.TryGetValue(projectId, out var redo)) return;
        var document = new CanvasHistoryDocument(undo.Take(100).ToList(), redo.Take(100).ToList());
        var path = GetCanvasHistoryPath(projectId);
        var temp = path + ".tmp";
        await using (var stream = File.Create(temp))
            await JsonSerializer.SerializeAsync(stream, document, CanvasHistoryJsonOptions);
        File.Move(temp, path, true);
    }

    private async Task RecordCanvasHistoryAsync()
    {
        if (_selectedProject is null || _restoringCanvasHistory) return;
        var projectId = _selectedProject.Id;
        await EnsureCanvasHistoryLoadedAsync(projectId);
        if (!_canvasUndoByProject.TryGetValue(projectId, out var undo)) return;
        undo.Push(new CanvasHistoryState(projectId,
            (await _canvasStore.GetForProjectAsync(projectId)).ToList(),
            (await _canvasConnectionStore.GetForProjectAsync(projectId)).ToList()));
        if (undo.Count > 100)
        {
            var keep = undo.Take(100).Reverse().ToArray();
            undo.Clear();
            foreach (var state in keep) undo.Push(state);
        }
        _canvasRedoByProject[projectId].Clear();
        await SaveCanvasHistoryAsync(projectId);
        UpdateCanvasHistoryButtons();
    }

    private void UpdateCanvasHistoryButtons()
    {
        var projectId = _selectedProject?.Id;
        if (projectId is Guid id && _canvasUndoByProject.TryGetValue(id, out var undo) && _canvasRedoByProject.TryGetValue(id, out var redo))
        {
            if (CanvasUndoButton is not null) CanvasUndoButton.IsEnabled = undo.Count > 0;
            if (CanvasRedoButton is not null) CanvasRedoButton.IsEnabled = redo.Count > 0;
        }
        else
        {
            if (CanvasUndoButton is not null) CanvasUndoButton.IsEnabled = false;
            if (CanvasRedoButton is not null) CanvasRedoButton.IsEnabled = false;
        }
    }

    private async Task RestoreCanvasHistoryAsync(bool undo)
    {
        if (_selectedProject is null) return;
        var projectId = _selectedProject.Id;
        await EnsureCanvasHistoryLoadedAsync(projectId);
        if (!_canvasUndoByProject.TryGetValue(projectId, out var undoStack) || !_canvasRedoByProject.TryGetValue(projectId, out var redoStack)) return;
        var source = undo ? undoStack : redoStack;
        var target = undo ? redoStack : undoStack;
        if (source.Count == 0) return;
        var current = new CanvasHistoryState(projectId,
            (await _canvasStore.GetForProjectAsync(projectId)).ToList(),
            (await _canvasConnectionStore.GetForProjectAsync(projectId)).ToList());
        var state = source.Pop();
        target.Push(current);
        _restoringCanvasHistory = true;
        try
        {
            await _canvasStore.ReplaceForProjectAsync(projectId, state.Nodes);
            await _canvasConnectionStore.ReplaceForProjectAsync(projectId, state.Connections);
            await SaveCanvasHistoryAsync(projectId);
            await LoadCanvasAsync(projectId);
        }
        catch
        {
            source.Push(state);
            target.Pop();
            throw;
        }
        finally
        {
            _restoringCanvasHistory = false;
            UpdateCanvasHistoryButtons();
        }
    }

    private async void CanvasUndo_Click(object sender, RoutedEventArgs e) => await RestoreCanvasHistoryAsync(true);
    private async void CanvasRedo_Click(object sender, RoutedEventArgs e) => await RestoreCanvasHistoryAsync(false);

    private void MainWindow_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        var ctrl = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        if (!ctrl) return;
        if (e.Key == VirtualKey.Z) { e.Handled = true; _ = RestoreCanvasHistoryAsync(true); }
        else if (e.Key == VirtualKey.Y) { e.Handled = true; _ = RestoreCanvasHistoryAsync(false); }
    }

}
