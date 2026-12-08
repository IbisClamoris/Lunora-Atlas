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
    private void RenderAtlasInsights(IReadOnlyList<DaylineTask> tasks, IReadOnlyList<AssistantStageContext> stages, IReadOnlyList<AssistantDependencyContext> dependencies, DateTimeOffset now)
    {
        AtlasInsightCards.Children.Clear();
        var active = tasks.Where(t => t.Status is not TaskState.Completed and not TaskState.Cancelled).ToArray();
        var overdue = active.Where(t => t.DueAt is not null && t.DueAt < now).OrderBy(t => t.DueAt).ToArray();
        var priority = active.Where(t => t.Priority is TaskPriority.High or TaskPriority.Urgent).OrderBy(t => t.DueAt ?? DateTimeOffset.MaxValue).ToArray();
        var noDeadline = priority.Where(t => t.DueAt is null).ToArray();
        var stageRisks = stages.Where(s => s.EndsOn is not null && s.EndsOn < DateOnly.FromDateTime(now.LocalDateTime) && !s.Status.Equals("Completed", StringComparison.OrdinalIgnoreCase)).ToArray();
        AddInsightSection("РИСКИ", "Сигналы, которые требуют внимания", overdue.Length + noDeadline.Length + stageRisks.Length == 0 ? "По заполненным данным явных просрочек и этапов с истёкшей датой нет." : $"Просрочено задач: {overdue.Length} · важных без срока: {noDeadline.Length} · этапов с истёкшей датой: {stageRisks.Length}", overdue.Concat(noDeadline).DistinctBy(t => t.Id).Take(5).Select(t => (t.Title, t.DueAt is null ? "Высокий приоритет · срок не задан" : $"Просрочено · {t.DueAt.Value.ToLocalTime():dd.MM.yyyy}", t.Id)).ToArray());
        var unresolvedDependencies = dependencies.Where(d =>
        {
            var target = tasks.FirstOrDefault(t => string.Equals(t.Title, d.Task, StringComparison.OrdinalIgnoreCase));
            var prerequisite = tasks.FirstOrDefault(t => string.Equals(t.Title, d.Prerequisite, StringComparison.OrdinalIgnoreCase));
            return target is not null && target.Status is not TaskState.Completed and not TaskState.Cancelled && prerequisite is not null && prerequisite.Status is not TaskState.Completed and not TaskState.Cancelled;
        }).ToArray();
        var dependencyItems = unresolvedDependencies.Take(6).Select(d => { var target = tasks.FirstOrDefault(t => string.Equals(t.Title, d.Task, StringComparison.OrdinalIgnoreCase)); return (d.Task, "Ожидает: " + d.Prerequisite, target?.Id ?? Guid.Empty); }).ToArray();
        AddInsightSection("ЗАВИСИМОСТИ", "Последовательность выполнения задач", dependencyItems.Length == 0 ? "Незавершённых блокирующих зависимостей нет." : $"Незавершённых связей: {unresolvedDependencies.Length}. Показаны первые {dependencyItems.Length}.", dependencyItems);
        var stageItems = stages.OrderBy(s => s.EndsOn ?? DateOnly.MaxValue).Take(6).Select(s => (s.Name, $"{StageStatusLabel(s.Status)} · {(s.EndsOn is DateOnly end ? "до " + end.ToString("dd.MM.yyyy") : "без даты завершения")}", Guid.Empty)).ToArray();
        AddInsightSection("ЭТАПЫ", "Состояние и ближайшие контрольные точки", stageItems.Length == 0 ? "Этапы проекта пока не созданы." : $"Завершено {stages.Count(s => s.Status.Equals("Completed", StringComparison.OrdinalIgnoreCase))} из {stages.Count} этапов.", stageItems);
        var recommendations = new List<(string Title, string Detail, Guid Id)>();
        recommendations.AddRange(overdue.Take(3).Select(t => ("Проверить срок: " + t.Title, "Открыть задачу и подтвердить актуальный дедлайн", t.Id)));
        recommendations.AddRange(noDeadline.Take(3).Select(t => ("Назначить срок: " + t.Title, "Важная задача пока не имеет дедлайна", t.Id)));
        foreach (var dep in unresolvedDependencies.Take(2)) { var prerequisite = tasks.FirstOrDefault(t => string.Equals(t.Title, dep.Prerequisite, StringComparison.OrdinalIgnoreCase)); if (prerequisite is not null && prerequisite.Status is not TaskState.Completed and not TaskState.Cancelled) recommendations.Add(("Разблокировать цепочку: " + dep.Task, "Сначала проверить: " + dep.Prerequisite, prerequisite.Id)); }
        AddInsightSection("РЕКОМЕНДАЦИИ", "Следующие действия на основе текущих данных", recommendations.Count == 0 ? "Срочных корректировок по заполненным данным не обнаружено. Можно продолжать работу по текущему плану." : "Это предложения, данные проекта не меняются без твоего подтверждения.", recommendations.DistinctBy(x => (x.Title, x.Id)).Take(6).ToArray());
    }

    private void AddInsightSection(string title, string subtitle, string detail, (string Title, string Detail, Guid Id)[] items)
    {
        var card = new Border { Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AtlasSidebarBrush"], BorderBrush = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AtlasBorderBrush"], BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(12), Margin = new Thickness(0, 0, 0, 8) };
        var stack = new StackPanel { Spacing = 7 };
        stack.Children.Add(new TextBlock { Text = title, FontSize = 10, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AtlasAccentBrush"] });
        stack.Children.Add(new TextBlock { Text = subtitle, FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AtlasTextBrush"], TextWrapping = TextWrapping.Wrap });
        stack.Children.Add(new TextBlock { Text = detail, FontSize = 11, Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AtlasSecondaryBrush"], TextWrapping = TextWrapping.Wrap });
        foreach (var item in items) { var line = new Grid { ColumnSpacing = 10, Margin = new Thickness(0, 3, 0, 0) }; line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); var text = new StackPanel { Spacing = 2 }; text.Children.Add(new TextBlock { Text = item.Title, FontSize = 11, FontWeight = Microsoft.UI.Text.FontWeights.Medium, Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AtlasTextBrush"], TextWrapping = TextWrapping.Wrap }); text.Children.Add(new TextBlock { Text = item.Detail, FontSize = 10, Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AtlasSecondaryBrush"], TextWrapping = TextWrapping.Wrap }); line.Children.Add(text); if (item.Id != Guid.Empty) { var button = new Button { Content = "Открыть", Tag = item.Id, Padding = new Thickness(9, 4, 9, 4), FontSize = 10, VerticalAlignment = VerticalAlignment.Center }; button.Click += EditTask_Click; Grid.SetColumn(button, 1); line.Children.Add(button); } stack.Children.Add(line); }
        card.Child = stack; AtlasInsightCards.Children.Add(card);
    }

    private async Task<List<PlanChangeAuditEntry>> LoadPlanChangeHistoryAsync()
    {
        if (!File.Exists(PlanChangeAuditPath)) return [];
        await using var stream = File.OpenRead(PlanChangeAuditPath);
        return await JsonSerializer.DeserializeAsync<List<PlanChangeAuditEntry>>(stream) ?? [];
    }
    private async Task SavePlanChangeAuditAsync(PlanChangeAuditEntry entry)
    {
        var history = await LoadPlanChangeHistoryAsync(); history.Add(entry);
        var temp = PlanChangeAuditPath + ".tmp";
        await using (var stream = File.Create(temp)) await JsonSerializer.SerializeAsync(stream, history, new JsonSerializerOptions { WriteIndented = true });
        File.Move(temp, PlanChangeAuditPath, true);
    }
    private async Task SavePlanChangeHistoryAsync(List<PlanChangeAuditEntry> history)
    {
        var temp = PlanChangeAuditPath + ".tmp";
        await using (var stream = File.Create(temp)) await JsonSerializer.SerializeAsync(stream, history, new JsonSerializerOptions { WriteIndented = true });
        File.Move(temp, PlanChangeAuditPath, true);
    }

    private async Task UndoPlanChangeAsync(Guid entryId)
    {
        var history = await LoadPlanChangeHistoryAsync();
        var index = history.FindIndex(x => x.Id == entryId);
        if (index < 0) { DaylineResponse.Text = L("Запись истории не найдена."); return; }
        var entry = history[index];
        if (entry.UndoneAt is not null) { DaylineResponse.Text = L("Этот план уже отменён."); return; }
        var liveTasks = await _store.GetAllAsync();
        var conflicts = entry.Changes.Where(change => liveTasks.FirstOrDefault(t => t.Id == change.TaskId)?.DueAt != change.NewDueAt).ToArray();
        if (conflicts.Length > 0)
        {
            var names = string.Join("\n", conflicts.Select(x => "• " + x.TaskTitle));
            var warning = new ContentDialog { XamlRoot = Content.XamlRoot, Title = "Нельзя безопасно отменить план", Content = "После применения плана эти задачи были изменены или удалены:\n" + names + "\n\nЧтобы не затереть более новые изменения, отмена не выполнена.", CloseButtonText = "Понятно", DefaultButton = ContentDialogButton.Close };
            await ShowLocalizedDialogAsync(warning); return;
        }
        var summary = string.Join("\n", entry.Changes.Select(x => "• " + x.TaskTitle + ": " + x.NewDueAt.ToLocalTime().ToString("dd.MM.yyyy HH:mm") + " → " + (x.PreviousDueAt?.ToLocalTime().ToString("dd.MM.yyyy HH:mm") ?? "Без срока")));
        var confirm = new ContentDialog { XamlRoot = Content.XamlRoot, Title = "Отменить этот план?", Content = summary + "\n\nAtlas вернёт только сроки, изменённые этим планом. Остальные поля задач и зависимости останутся нетронутыми.", PrimaryButtonText = "Отменить изменения", CloseButtonText = "Оставить как есть", DefaultButton = ContentDialogButton.Close };
        if (await ShowLocalizedDialogAsync(confirm) != ContentDialogResult.Primary) return;
        liveTasks = await _store.GetAllAsync();
        conflicts = entry.Changes.Where(change => liveTasks.FirstOrDefault(t => t.Id == change.TaskId)?.DueAt != change.NewDueAt).ToArray();
        if (conflicts.Length > 0)
        {
            DaylineResponse.Text = L("Задачи успели измениться после проверки. Отмена остановлена, чтобы не перезаписать новые данные."); return;
        }
        var undone = await _store.TryUpdateDueDatesAsync(entry.Changes.Select(change => new DueDateChange(change.TaskId, change.NewDueAt, change.PreviousDueAt)).ToArray());
        if (!undone)
        {
            DaylineResponse.Text = L("Задачи изменились во время отмены. Ничего не отменено, новые данные сохранены.");
            return;
        }        history[index] = entry with { UndoneAt = DateTimeOffset.Now };
        await SavePlanChangeHistoryAsync(history);
        DaylineResponse.Text = L("План отменён. Сроки возвращены к предыдущим значениям. Запись сохранена в истории.");
        await RenderPlanChangeHistoryAsync();
        await RefreshAsync();
        if (_hasBuiltPlan) await BuildPlanAsync();
    }
    private async Task RenderPlanChangeHistoryAsync()
    {
        var history = (await LoadPlanChangeHistoryAsync()).OrderByDescending(x => x.AppliedAt).Take(20).ToArray();
        AtlasInsightPanel.Visibility = Visibility.Visible; AtlasInsightCards.Children.Clear();
        if (history.Length == 0)
        {
            AddInsightSection("ИСТОРИЯ ИЗМЕНЕНИЙ", "Подтверждённые планы исправления", "История пока пуста.", []);
            if (_languageInitialized) ApplyLanguageToVisualTree();
            return;
        }
        foreach (var entry in history) await RenderPlanChangeEntryAsync(entry);
        if (_languageInitialized) ApplyLanguageToVisualTree();
    }
    private Task RenderPlanChangeEntryAsync(PlanChangeAuditEntry entry)
    {
        var card = new Border { Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AtlasSidebarBrush"], BorderBrush = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AtlasBorderBrush"], BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(14), Margin = new Thickness(0, 0, 0, 9) };
        var stack = new StackPanel { Spacing = 8 };
        stack.Children.Add(new TextBlock { Text = "ИЗМЕНЕНИЯ ПЛАНА · " + entry.AppliedAt.ToLocalTime().ToString("dd.MM.yyyy HH:mm"), FontSize = 10, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AtlasAccentBrush"] });
        stack.Children.Add(new TextBlock { Text = entry.Project + " · обновлено задач: " + entry.Changes.Count, FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AtlasTextBrush"], TextWrapping = TextWrapping.Wrap });        if (entry.UndoneAt is DateTimeOffset undoneAt)
            stack.Children.Add(new TextBlock { Text = "ОТМЕНЕНО · " + undoneAt.ToLocalTime().ToString("dd.MM.yyyy HH:mm"), FontSize = 10, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AtlasWarningBrush"] });
        foreach (var change in entry.Changes)
        {
            var row = new Grid { ColumnSpacing = 10 }; row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var details = new StackPanel { Spacing = 2 }; details.Children.Add(new TextBlock { Text = change.TaskTitle, FontSize = 11, FontWeight = Microsoft.UI.Text.FontWeights.Medium, Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AtlasTextBrush"], TextWrapping = TextWrapping.Wrap });
            details.Children.Add(new TextBlock { Text = (change.PreviousDueAt?.ToLocalTime().ToString("dd.MM.yyyy HH:mm") ?? "Без срока") + " → " + change.NewDueAt.ToLocalTime().ToString("dd.MM.yyyy HH:mm"), FontSize = 11, Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AtlasSecondaryBrush"] }); row.Children.Add(details);
            var open = new Button { Content = "Открыть", Tag = change.TaskId, Padding = new Thickness(9, 4, 9, 4), FontSize = 10, VerticalAlignment = VerticalAlignment.Center }; open.Click += EditTask_Click; Grid.SetColumn(open, 1); row.Children.Add(open); stack.Children.Add(row);
        }
        if (entry.DependencyNotes.Count > 0) { stack.Children.Add(new TextBlock { Text = "ЗАВИСИМОСТИ", FontSize = 10, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AtlasAccentBrush"] }); foreach (var note in entry.DependencyNotes) stack.Children.Add(new TextBlock { Text = "• " + note, FontSize = 11, Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AtlasSecondaryBrush"], TextWrapping = TextWrapping.Wrap }); }
        if (entry.UnchangedTasks.Count > 0) { stack.Children.Add(new TextBlock { Text = "БЕЗ ИЗМЕНЕНИЙ", FontSize = 10, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AtlasAccentBrush"] }); foreach (var name in entry.UnchangedTasks) stack.Children.Add(new TextBlock { Text = "• " + name, FontSize = 11, Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AtlasSecondaryBrush"], TextWrapping = TextWrapping.Wrap }); }        if (entry.UndoneAt is null)
        {
            var undo = new Button { Content = "Отменить план", Tag = entry.Id, HorizontalAlignment = HorizontalAlignment.Right, Padding = new Thickness(12, 6, 12, 6), FontSize = 10 };
            undo.Click += async (_, _) => await UndoPlanChangeAsync(entry.Id);
            stack.Children.Add(undo);
        }
        card.Child = stack; AtlasInsightCards.Children.Add(card); return Task.CompletedTask;
    }
    private static string StageStatusLabel(string status) => status switch { "Active" => "В работе", "Completed" => "Завершён", "OnHold" => "Приостановлен", _ => "Запланирован" };

}
