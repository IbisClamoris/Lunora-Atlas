using System.Text.Json;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Diagnostics;
using Microsoft.Windows.Storage.Pickers;
using Lunora.Dayline.Core;
using TaskState = Lunora.Dayline.Core.TaskStatus;
using Microsoft.UI.Dispatching;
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
    private async void DaylineCommand_Click(object sender, RoutedEventArgs e)

    {

        await ProcessDaylineCommandAsync();

    }



    private async void DaylineCommandInput_KeyDown(object sender, KeyRoutedEventArgs e)

    {

        if (e.Key == VirtualKey.Enter)

        {

            e.Handled = true;

            await ProcessDaylineCommandAsync();

        }

    }



    private void RestoreAtlasComposerState()
    {
        AtlasThinkingPanel.Visibility = Visibility.Collapsed;
        DaylineSendButton.IsEnabled = true;
        DaylineSendButton.Content = L("Отправить");
        DaylineCommandInput.IsEnabled = true;
    }

    private async Task ProcessDaylineCommandAsync()

    {

        var command = DaylineCommandInput.Text.Trim();

        if (command.Length == 0) return;



        DaylineCommandInput.IsEnabled = false;
        DaylineSendButton.IsEnabled = false;
        DaylineSendButton.Content = L("Думаю…");
        AtlasThinkingTitle.Text = L("Атлас анализирует запрос");
        AtlasThinkingSubtitle.Text = _atlasSelectedProjectId is Guid ? L("Изучаю задачи и материалы выбранного проекта…") : L("Собираю контекст проектов и задач…");
        AtlasThinkingPanel.Visibility = Visibility.Visible;
        try
        {

            var all = await _store.GetAllAsync();

            var active = all.Where(x => x.Status is not TaskState.Completed and not TaskState.Cancelled).ToList();
            var assistantProjects = await _projectStore.GetAllAsync();

            var projectPlanMatch = Regex.Match(command, @"^(?:(?:составь|покажи|построй)\s+(?:план|сценарий)\s+проекта|проанализируй\s+проект)\s+(.+)$", RegexOptions.IgnoreCase);
            if (projectPlanMatch.Success)
            {
                var projectName = projectPlanMatch.Groups[1].Value.Trim().Trim('"', '«', '»');
                var project = assistantProjects.FirstOrDefault(x => string.Equals(x.Name, projectName, StringComparison.OrdinalIgnoreCase));
                if (project is null)
                {
                    var matches = assistantProjects.Where(x => x.Name.Contains(projectName, StringComparison.OrdinalIgnoreCase)).ToArray();
                    DaylineResponse.Text = matches.Length == 1 ? $"Уточни команду: составить план проекта {matches[0].Name}." : matches.Length > 1 ? "Нашла несколько проектов: " + string.Join(", ", matches.Select(x => x.Name)) : $"Не нашла проект «{projectName}». Проверь название.";
                    return;
                }
                var stages = await _assistantStageStore.GetForProjectAsync(project.Id);
                var projectTasks = all.Where(t => string.Equals(t.Project, project.Name, StringComparison.OrdinalIgnoreCase)).ToArray();
                var projectIds = projectTasks.Select(t => t.Id).ToHashSet();
                var dependencies = (await _taskDependencyStore.GetAllAsync()).Where(d => projectIds.Contains(d.ProjectTaskId) && projectIds.Contains(d.PrerequisiteTaskId)).ToArray();
                var plan = AtlasProjectPlanner.Build(project.Name, projectTasks, stages, dependencies, DateTimeOffset.Now);
                var audit = AtlasProjectPlanner.Audit(project.Name, projectTasks, stages, dependencies);
                var comparison = AtlasProjectPlanner.CompareScenarios(project.Name, projectTasks, stages, dependencies, DateTimeOffset.Now, _plannerSettings.Start, _plannerSettings.End);
                var scenario = comparison.Baseline;
                var hours = TimeSpan.FromMinutes(scenario.TotalEstimatedMinutes);
                var forecast = scenario.ForecastFinish is DateTimeOffset finish ? finish.ToLocalTime().ToString("dd.MM.yyyy HH:mm") : scenario.IsForecastComplete ? "Нет активных работ" : "Недостаточно оценок для точной даты";
                var stageLines = scenario.Stages.Select(stage => "• " + stage.Name + ": " + stage.CompletedTasks + " завершено / " + stage.ActiveTasks + " активно · " + FormatDurationLabel(TimeSpan.FromMinutes(stage.EstimatedMinutes)) + (stage.EndsOn is DateOnly endDate ? " · до " + endDate.ToString("dd.MM.yyyy") : "") + (stage.MissingEstimates > 0 ? " · без оценки: " + stage.MissingEstimates : ""));
                var taskLines = scenario.Tasks.Take(20).Select(item => item.Order + ". " + (item.IsCritical ? "◆ " : "") + item.Title + " · " + item.Stage + " · " + (item.EstimateMinutes is int estimate ? FormatDurationLabel(TimeSpan.FromMinutes(estimate)) : "нет оценки") + (item.PlannedFinish is DateTimeOffset planned ? " · план: " + planned.ToLocalTime().ToString("dd.MM HH:mm") : "") + (item.DueAt is DateTimeOffset due ? " · срок: " + due.ToLocalTime().ToString("dd.MM HH:mm") : "") + (item.BlockedBy is not null ? " · блокируется: " + item.BlockedBy : ""));
                var criticalText = scenario.CriticalPathMinutes > 0 ? FormatDurationLabel(TimeSpan.FromMinutes(scenario.CriticalPathMinutes)) : "не определён";
                var riskText = scenario.Risks.Count == 0 ? "Риски по структуре проекта не обнаружены." : string.Join("\n", scenario.Risks.Take(10).Select(x => "• " + x));
                string ForecastLabel(AtlasProjectPlanner.ProjectExecutionScenario item) =>
                    item.ForecastFinish is DateTimeOffset date ? date.ToLocalTime().ToString("dd.MM.yyyy HH:mm") :
                    item.IsForecastComplete ? "Нет активных работ" : "Нет точной даты (не хватает оценок)";
                var comparisonText = "\n\nСРАВНЕНИЕ СЦЕНАРИЕВ\n" +
                    "• Базовый (" + scenario.WorkdayStart.ToString("HH:mm") + "–" + scenario.WorkdayEnd.ToString("HH:mm") + "): " + ForecastLabel(comparison.Baseline) + "\n" +
                    "• Ускоренный (" + comparison.Accelerated.WorkdayStart.ToString("HH:mm") + "–" + comparison.Accelerated.WorkdayEnd.ToString("HH:mm") + "): " + ForecastLabel(comparison.Accelerated) + "\n" +
                    "• Ограниченная доступность (" + comparison.LimitedAvailability.WorkdayStart.ToString("HH:mm") + "–" + comparison.LimitedAvailability.WorkdayEnd.ToString("HH:mm") + "): " + ForecastLabel(comparison.LimitedAvailability) +
                    "\nДопущения: оценки задач неизменны; сценарии отражают только доступные часы в день, а не число исполнителей.";                DaylineResponse.Text = L("СЦЕНАРИЙ ВЫПОЛНЕНИЯ · ") + project.Name + "\n\nПРОГРЕСС\nЗавершено: " + scenario.CompletedTasks + " · Активно: " + scenario.ActiveTasks + "\nОценённая работа: " + hours.TotalHours.ToString("0.#") + " ч · критический путь: " + criticalText + "\nПрогноз завершения: " + forecast + (scenario.IsForecastComplete ? "" : " (нижняя граница, часть оценок отсутствует)") + "\nРабочее окно: " + scenario.WorkdayStart.ToString("HH:mm") + "–" + scenario.WorkdayEnd.ToString("HH:mm") + "\n\nЭТАПЫ\n" + (scenario.Stages.Count == 0 ? "Этапы ещё не созданы." : string.Join("\n", stageLines)) + "\n\nПОСЛЕДОВАТЕЛЬНОСТЬ РАБОТ\n" + (taskLines.Any() ? string.Join("\n", taskLines) : "Активных задач нет.") + (scenario.Tasks.Count > 20 ? "\nПоказаны первые 20 из " + scenario.Tasks.Count + "." : "") + "\n\nПРОВЕРКА РИСКОВ\n" + riskText + comparisonText + "\n\nСценарий рекомендательный. Структура проекта и сроки не изменены.";                DaylineCommandInput.Text = "";
                return;
            }
            if (Regex.IsMatch(command, @"^(?:покажи|открой|просмотри)\s+(?:историю|журнал)\s+(?:изменений\s+)?плана$", RegexOptions.IgnoreCase))
            {
                await RenderPlanChangeHistoryAsync();
                DaylineCommandInput.Text = "";
                return;
            }
            if (Regex.IsMatch(command, @"^(?:предложи план исправления|исправь риски|разбери просрочки и предложи перенос|помоги разобрать просроченные задачи)$", RegexOptions.IgnoreCase))
            {
                var now = DateTimeOffset.Now;
                var overdueTasks = active.Where(x => x.DueAt is not null && x.DueAt.Value < now).OrderBy(x => x.DueAt).ToArray();
                var highWithoutDeadline = active.Where(x => x.DueAt is null && (x.Priority is TaskPriority.High or TaskPriority.Urgent)).ToArray();
                if (overdueTasks.Length == 0 && highWithoutDeadline.Length == 0)
                {
                    DaylineResponse.Text = L("Просроченных задач и важных задач без срока нет. План исправления не требуется.");
                    DaylineCommandInput.Text = "";
                    return;
                }

                DateOnly NextWorkday(DateOnly date)
                {
                    var next = date.AddDays(1);
                    while (next.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) next = next.AddDays(1);
                    return next;
                }
                var defaultDate = NextWorkday(DateOnly.FromDateTime(now.LocalDateTime));
                var planPanel = new StackPanel { Spacing = 10, MaxWidth = 680 };
                planPanel.Children.Add(new TextBlock { Text = "Проверь предлагаемые сроки. Для каждой задачи можно изменить дату или исключить её из плана. Выбранные изменения будут применены только после второго подтверждения.", TextWrapping = TextWrapping.Wrap });
                var proposals = new List<(DaylineTask Task, CheckBox Include, DatePicker Date, TimePicker Time, bool HadDeadline)>();
                void AddProposal(DaylineTask task, bool selected, DateTime initialDate, string note)
                {
                    var row = new StackPanel { Spacing = 5, Margin = new Thickness(0, 5, 0, 8) };
                    var check = new CheckBox { IsChecked = selected, Content = task.Title, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
                    var oldLabel = new TextBlock { Text = task.DueAt is DateTimeOffset old ? "Сейчас: " + old.ToLocalTime().ToString("dd.MM.yyyy HH:mm") : "Сейчас: срок не задан", FontSize = 11, Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AtlasSecondaryBrush"] };
                    var date = new DatePicker { Date = initialDate, HorizontalAlignment = HorizontalAlignment.Stretch };
                    var time = new TimePicker { Time = task.DueAt?.ToLocalTime().TimeOfDay ?? new TimeSpan(9, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch };
                    row.Children.Add(check); row.Children.Add(oldLabel);
                    row.Children.Add(new TextBlock { Text = note, FontSize = 11, TextWrapping = TextWrapping.Wrap, Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AtlasSecondaryBrush"] });
                    row.Children.Add(date); row.Children.Add(time);
                    planPanel.Children.Add(row);
                    proposals.Add((task, check, date, time, task.DueAt is not null));
                }
                if (overdueTasks.Length > 0)
                {
                    planPanel.Children.Add(new TextBlock { Text = $"ПРОСРОЧЕННЫЕ ЗАДАЧИ · {overdueTasks.Length}", FontSize = 10, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
                    foreach (var task in overdueTasks)
                    {
                        var old = task.DueAt!.Value.ToLocalTime();
                        var proposed = NextWorkday(DateOnly.FromDateTime(now.LocalDateTime)).ToDateTime(TimeOnly.FromDateTime(old.DateTime));
                        AddProposal(task, true, proposed, "Предложение: следующий рабочий день. Время исходного срока сохранено.");
                    }
                }
                if (highWithoutDeadline.Length > 0)
                {
                    planPanel.Children.Add(new TextBlock { Text = $"ВАЖНЫЕ ЗАДАЧИ БЕЗ СРОКА · {highWithoutDeadline.Length}", FontSize = 10, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 0) });
                    foreach (var task in highWithoutDeadline.Take(12))
                        AddProposal(task, false, defaultDate.ToDateTime(new TimeOnly(9, 0)), "Срок не назначен. Включи задачу в план, только если готова установить дедлайн.");
                    if (highWithoutDeadline.Length > 12) planPanel.Children.Add(new TextBlock { Text = $"Ещё {highWithoutDeadline.Length - 12} важных задач без срока не показаны." });
                }

                var dependencies = await _taskDependencyStore.GetAllAsync();
                var taskById = all.ToDictionary(t => t.Id);
                var impactText = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 11, Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AtlasSecondaryBrush"] };
                void UpdateImpactPreview()
                {
                    var selectedIds = proposals.Where(p => p.Include.IsChecked == true).Select(p => p.Task.Id).ToHashSet();
                    var impact = new List<string>();
                    foreach (var proposal in proposals.Where(p => selectedIds.Contains(p.Task.Id)))
                    {
                        var date = proposal.Date.Date;
                        var due = new DateTimeOffset(date.DateTime.Date.Add(proposal.Time.Time), TimeZoneInfo.Local.GetUtcOffset(date.DateTime.Date.Add(proposal.Time.Time)));
                        foreach (var edge in dependencies.Where(d => d.PrerequisiteTaskId == proposal.Task.Id))
                        {
                            if (!taskById.TryGetValue(edge.ProjectTaskId, out var dependent) || dependent.Status is TaskState.Completed or TaskState.Cancelled) continue;
                            if (dependent.DueAt is DateTimeOffset dependentDue && dependentDue <= due)
                                impact.Add($"«{dependent.Title}» зависит от «{proposal.Task.Title}», но её срок ({dependentDue.ToLocalTime():dd.MM.yyyy}) не позже нового срока предварительной задачи ({due.ToLocalTime():dd.MM.yyyy}). Её срок не будет изменён автоматически.");
                            else impact.Add($"Связанная задача «{dependent.Title}» зависит от «{proposal.Task.Title}». Её срок останется прежним.");
                        }
                    }
                    impactText.Text = impact.Count == 0 ? "Зависимые задачи не требуют переноса по выбранным изменениям." : "ВЛИЯНИЕ НА ЗАВИСИМОСТИ\n" + string.Join("\n", impact.Distinct().Take(8));
                }
                foreach (var proposal in proposals) { proposal.Include.Checked += (_, _) => UpdateImpactPreview(); proposal.Include.Unchecked += (_, _) => UpdateImpactPreview(); proposal.Date.DateChanged += (_, _) => UpdateImpactPreview(); proposal.Time.TimeChanged += (_, _) => UpdateImpactPreview(); }
                planPanel.Children.Add(impactText);
                UpdateImpactPreview();
                var preview = new ContentDialog { XamlRoot = Content.XamlRoot, Title = "План исправления рисков", Content = new ScrollViewer { Content = planPanel, MaxHeight = 560 }, PrimaryButtonText = "Проверить план", CloseButtonText = "Не менять", DefaultButton = ContentDialogButton.Primary };
                if (await ShowLocalizedDialogAsync(preview) == ContentDialogResult.Primary)
                {
                    var selected = proposals.Where(p => p.Include.IsChecked == true).ToArray();
                    if (selected.Length == 0)
                    {
                        DaylineResponse.Text = L("В плане нет выбранных изменений. Все сроки остались прежними.");
                    }
                    else
                    {
                        var changes = selected.Select(p =>
                        {
                            var date = p.Date.Date;
                            var local = date.DateTime.Date.Add(p.Time.Time);
                            return (p.Task, Due: new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local)));
                        }).ToArray();
                        var summary = string.Join("\n", changes.Select(c => $"• {c.Task.Title}: {(c.Task.DueAt is DateTimeOffset old ? old.ToLocalTime().ToString("dd.MM.yyyy HH:mm") : "без срока")} → {c.Due.ToLocalTime():dd.MM.yyyy HH:mm}"));
                        var confirm = new ContentDialog { XamlRoot = Content.XamlRoot, Title = $"Подтвердить {changes.Length} изменений?", Content = new ScrollViewer { Content = new TextBlock { Text = summary + "\n\nСвязанные задачи не будут автоматически перенесены. Изменения сроков можно будет проверить в проекте.", TextWrapping = TextWrapping.Wrap }, MaxHeight = 420 }, PrimaryButtonText = "Применить изменения", CloseButtonText = "Вернуться без изменений", DefaultButton = ContentDialogButton.Close };
                        if (await ShowLocalizedDialogAsync(confirm) == ContentDialogResult.Primary)
                        {
                            var liveTasks = await _store.GetAllAsync();
                            var stale = changes.Where(c => liveTasks.FirstOrDefault(t => t.Id == c.Task.Id)?.DueAt != c.Task.DueAt).ToArray();
                            if (stale.Length > 0)
                            {
                                DaylineResponse.Text = L("План устарел: сроки некоторых задач изменились после построения предложения. Ничего не применено. Построй план заново.");
                                DaylineCommandInput.Text = "";
                                return;
                            }
                            var applied = await _store.TryUpdateDueDatesAsync(changes.Select(c => new DueDateChange(c.Task.Id, c.Task.DueAt, c.Due)).ToArray());
                            if (!applied)
                            {
                                DaylineResponse.Text = L("План не применён: одна из задач изменилась или была удалена. Никакие сроки не обновлены. Построй план заново.");
                                DaylineCommandInput.Text = "";
                                return;
                            }                            var dependencyNotes = new List<string>();
                            foreach (var change in changes)
                                foreach (var edge in dependencies.Where(d => d.PrerequisiteTaskId == change.Task.Id))
                                {
                                    var dependent = taskById.GetValueOrDefault(edge.ProjectTaskId);
                                    if (dependent is null || dependent.Status is TaskState.Completed or TaskState.Cancelled) continue;
                                    var conflict = dependent.DueAt is DateTimeOffset dd && dd <= change.Due;
                                    var dependentDueText = dependent.DueAt?.ToLocalTime().ToString("dd.MM.yyyy HH:mm") ?? "no deadline";
                                    var newDueText = change.Due.ToLocalTime().ToString("dd.MM.yyyy HH:mm");
                                    dependencyNotes.Add(conflict ? "Conflict: dependent task " + dependent.Title + " has deadline " + dependentDueText + " which is not later than prerequisite new deadline " + newDueText + ". Its deadline was not changed." : "Dependent task " + dependent.Title + " keeps its existing deadline.");
                                }
                            var selectedIds = changes.Select(c => c.Task.Id).ToHashSet();
                            var unchanged = proposals.Where(p => !selectedIds.Contains(p.Task.Id)).Select(p => p.Task.Title + (p.Include.IsChecked == true ? " · исключена из применения" : " · оставлена без изменений")).ToArray();
                            var audit = new PlanChangeAuditEntry(Guid.NewGuid(), DateTimeOffset.Now, _atlasSelectedProjectId is Guid ? (_selectedProject?.Name ?? "Выбранный проект") : "Все проекты", changes.Select(c => new PlanChangeAuditItem(c.Task.Id, c.Task.Title, c.Task.DueAt, c.Due, "Перенос срока по подтверждённому плану исправления")).ToArray(), dependencyNotes.Distinct().ToArray(), unchanged);
                            await SavePlanChangeAuditAsync(audit);
                            await RenderPlanChangeEntryAsync(audit);
                            DaylineResponse.Text = $"План применён: обновлено сроков у {changes.Length} задач. Подробности и история изменений сохранены ниже.";
                            await RefreshAsync();
                            if (_hasBuiltPlan) await BuildPlanAsync();
                        }
                        else DaylineResponse.Text = L("Изменения отменены. Все сроки остались прежними.");
                    }
                }
                else DaylineResponse.Text = L("План отклонён. Все сроки остались прежними.");
                DaylineCommandInput.Text = "";
                return;
            }
            var isLocalAssistant = string.Equals(_plannerSettings.AssistantProvider, "Local", StringComparison.OrdinalIgnoreCase);
            var contextualReply = isLocalAssistant ? null : AssistantContextResponder.TryRespond(command, all, assistantProjects, DateTimeOffset.Now);
            if (contextualReply is not null)
            {
                DaylineResponse.Text = contextualReply;
                DaylineCommandInput.Text = "";
                return;
            }



            if (Regex.IsMatch(command, @"^(?:перепланируй(?:\s+мой)?\s+день|пересоставь\s+план|составь\s+план\s+заново|я\s+не\s+успеваю|не\s+успеваю)$", RegexOptions.IgnoreCase))

            {

                var schedule = await BuildPlanAsync();

                if (schedule is null) return;

                if (schedule.Unscheduled.Count == 0)

                {

                    DaylineResponse.Text = L("План обновлён. Все задачи поместились, переносить ничего не нужно.");

                    return;

                }



                var names = string.Join("\n", schedule.Unscheduled.Take(8).Select(x => $"• {x.Title}"));

                var more = schedule.Unscheduled.Count > 8 ? $"\nИ ещё {schedule.Unscheduled.Count - 8} задач." : "";

                var confirm = new ContentDialog

                {

                    XamlRoot = Content.XamlRoot,

                    Title = $"Не помещается: {schedule.Unscheduled.Count} задач",

                    Content = $"Вот что осталось за пределами сегодняшнего плана:\n{names}{more}\n\nПеренести эти задачи на завтра? Сроки изменятся только после подтверждения.",

                    PrimaryButtonText = "Перенести на завтра",

                    CloseButtonText = "Оставить как есть",

                    DefaultButton = ContentDialogButton.Close

                };



                if (await ShowLocalizedDialogAsync(confirm) == ContentDialogResult.Primary)

                {

                    var tomorrow = DateOnly.FromDateTime(DateTime.Today).AddDays(1);

                    foreach (var task in schedule.Unscheduled)

                    {

                        var hour = task.DueAt?.ToLocalTime().Hour ?? 9;

                        var minute = task.DueAt?.ToLocalTime().Minute ?? 0;

                        var due = new DateTimeOffset(tomorrow.ToDateTime(new TimeOnly(hour, minute)), DateTimeOffset.Now.Offset);

                        await _store.UpdateAsync(task.Id, new UpdateTaskRequest(DueAt: due));

                    }

                    DaylineResponse.Text = $"Перенесла {schedule.Unscheduled.Count} задач на завтра и сохранила их время, где оно было задано.";

                    await RefreshAsync();

                    await BuildPlanAsync();

                }

                else

                {

                    DaylineResponse.Text = L("Оставила сроки без изменений. План можно пересмотреть вручную.");

                }

                DaylineCommandInput.Text = "";

                return;

            }



            var reschedule = Regex.Match(command,

                @"^(?:перенеси|отложи)\s+(.+?)\s+на\s+(сегодня|завтра|послезавтра|\d{1,2}[./]\d{1,2}(?:[./]\d{2,4})?)$",

                RegexOptions.IgnoreCase);

            if (reschedule.Success)

            {

                var target = FindUniqueTask(active, reschedule.Groups[1].Value);

                if (target is null)

                {

                    DaylineResponse.Text = BuildMatchMessage(active, reschedule.Groups[1].Value);

                    return;

                }



                var dateDraft = _textParser.Parse(reschedule.Groups[2].Value);

                if (dateDraft.DueAt is null)

                {

                    DaylineResponse.Text = L("Не удалось распознать дату. Используй «сегодня», «завтра», «послезавтра» или дату в формате 05.12.");

                    return;

                }



                var dueAt = new DateTimeOffset(dateDraft.DueAt.Value.Year, dateDraft.DueAt.Value.Month,

                    dateDraft.DueAt.Value.Day, target.DueAt?.Hour ?? 9, target.DueAt?.Minute ?? 0, 0,

                    dateDraft.DueAt.Value.Offset);

                await _store.UpdateAsync(target.Id, new UpdateTaskRequest(DueAt: dueAt));

                DaylineResponse.Text = $"Перенесла «{target.Title}» на {dueAt:dd.MM.yyyy HH:mm}.";

                await RefreshAsync();

                DaylineCommandInput.Text = "";

                return;

            }



            var complete = Regex.Match(command,

                @"^(?:заверши|закончи|отметь(?:\s+как)?\s+выполненной|выполнил(?:а)?)\s+(.+)$",

                RegexOptions.IgnoreCase);

            if (complete.Success)

            {

                var target = FindUniqueTask(all.Where(x => x.Status is not TaskState.Completed and not TaskState.Cancelled), complete.Groups[1].Value);

                if (target is null)

                {

                    DaylineResponse.Text = BuildMatchMessage(active, complete.Groups[1].Value);

                    return;

                }



                await _store.UpdateAsync(target.Id, new UpdateTaskRequest(Status: TaskState.Completed));

                DaylineResponse.Text = $"Отметила «{target.Title}» выполненной.";

                await RefreshAsync();

                DaylineCommandInput.Text = "";

                return;

            }



            var lower = command.ToLowerInvariant();

            var today = DateOnly.FromDateTime(DateTime.Today);
            await LoadManualPlanOrderAsync(today);

            DateOnly? requestedDate = null;

            if (lower.Contains("завтра")) requestedDate = today.AddDays(1);

            else if (lower.Contains("послезавтра")) requestedDate = today.AddDays(2);

            else if (lower.Contains("сегодня")) requestedDate = today;



            if (lower.Contains("просроч") || lower.Contains("долг"))

            {

                var overdue = active.Where(x => x.DueAt is not null && x.DueAt.Value < DateTimeOffset.Now)

                    .OrderBy(x => x.DueAt).ToList();

                DaylineResponse.Text = FormatTaskList(overdue, "Сейчас просроченных задач нет.");

            }

            else if (requestedDate is not null || Regex.IsMatch(command, @"^\s*(?:покажи|выведи|перечисли|список)\s+(?:мои\s+)?задач(?:и|и\s+на\s+сегодня)?\s*$", RegexOptions.IgnoreCase) || lower.Contains("список дел") || lower.Contains("покажи дела") || lower.Contains("что у меня"))

            {

                var date = requestedDate ?? today;

                var matching = active.Where(x => x.DueAt is null

                    ? date == today

                    : DateOnly.FromDateTime(x.DueAt.Value.LocalDateTime) == date)

                    .OrderBy(x => x.DueAt).ThenByDescending(x => x.Priority).ToList();

                var label = date == today ? "На сегодня" : date == today.AddDays(1) ? "На завтра" : date == today.AddDays(2) ? "На послезавтра" : $"На {date:dd.MM}";

                DaylineResponse.Text = FormatTaskList(matching, $"{label} задач нет.");

            }

            else

            {

                var addMatch = Regex.Match(command,

                    @"^(?:добавь(?:\s+задачу)?|создай(?:\s+задачу)?|запиши|не\s+забудь|мне\s+нужно|надо)\s+(.+)$",

                    RegexOptions.IgnoreCase);

                if (addMatch.Success)

                {

                    var draft = _textParser.Parse(addMatch.Groups[1].Value);

                    if (string.IsNullOrWhiteSpace(draft.Title))

                    {

                        DaylineResponse.Text = L("Не получилось выделить название задачи. Напиши, что именно нужно сделать.");

                        return;

                    }



                    var created = await _store.CreateAsync(new CreateTaskRequest(

                        draft.Title,

                        Notes: draft.HasRecognizedDetails ? $"Исходная запись: {draft.OriginalText}" : null,

                        DueAt: draft.DueAt,

                        EstimateMinutes: draft.EstimateMinutes,

                        Priority: draft.Priority,

                        Project: draft.Project));

                    DaylineResponse.Text = $"Добавила «{created.Title}» во входящие. " +

                        (draft.DueAt is not null ? $"Срок: {draft.DueAt.Value.ToLocalTime():dd.MM.yyyy HH:mm}. " : "") +

                        (draft.EstimateMinutes is not null ? $"Оценка: {draft.EstimateMinutes} мин. " : "") +

                        (draft.Project is not null ? $"Проект: {draft.Project}." : "Можешь попросить включить её в план.");

                    await RefreshAsync();

                    DaylineCommandInput.Text = "";

                    return;

                }



                    if (string.Equals(_plannerSettings.AssistantProvider, "Local", StringComparison.OrdinalIgnoreCase))
                {
                    AtlasThinkingTitle.Text = L("Атлас работает с локальной моделью");
                    AtlasThinkingSubtitle.Text = L("Qwen3 4B · Генерирую ответ на основе контекста…");
                    AssistantProviderStatus.Text = _atlasSelectedProjectId is Guid ? L("Анализирую выбранный проект и его материалы…") : L("Обращаюсь к локальной модели Qwen3 4B Instruct…");
                    var provider = new OllamaAssistantProvider(AssistantHttpClient, enabled: true);
                    var scopedProjects = _atlasSelectedProjectId is Guid selectedProjectId ? assistantProjects.Where(p => p.Id == selectedProjectId).ToArray() : assistantProjects.ToArray();
                    var scopedProjectNames = scopedProjects.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    var scopedTasks = _atlasSelectedProjectId is Guid ? all.Where(t => t.Project is not null && scopedProjectNames.Contains(t.Project)).ToArray() : all.ToArray();
                    var scopedTaskIds = scopedTasks.Select(t => t.Id).ToHashSet();
                    var projectContext = scopedProjects.Select(p => new AssistantProjectContext(p.Name, p.Description, p.Status.ToString())).ToArray();
                                        var stageContext = new List<AssistantStageContext>();
                    foreach (var project in scopedProjects)
                    {
                        var stages = await _assistantStageStore.GetForProjectAsync(project.Id);
                        stageContext.AddRange(stages.Select(stage => new AssistantStageContext(project.Name, stage.Name, stage.Description, stage.Status, stage.StartsOn, stage.EndsOn, stage.Id.ToString())));
                    }
                    var stageById = stageContext.Where(x => Guid.TryParse(x.Id, out _)).ToDictionary(x => Guid.Parse(x.Id!), x => x.Name);
                    var taskContext = scopedTasks.Select(t => new AssistantTaskContext(t.Id.ToString(), t.Title, t.Project, t.Status.ToString(), t.Priority.ToString(), t.DueAt, t.EstimateMinutes, t.Notes, t.StartsAt, t.EndsAt, t.Assignee, t.ActualMinutes, t.StageId is Guid stageId && stageById.TryGetValue(stageId, out var stageName) ? stageName : null, t.StageId?.ToString())).ToArray();
                    var allDependencies = await _taskDependencyStore.GetAllAsync();
                    var taskNames = all.ToDictionary(x => x.Id, x => x.Title);
                    var dependencyContext = allDependencies
                        .Where(x => taskNames.ContainsKey(x.ProjectTaskId) && taskNames.ContainsKey(x.PrerequisiteTaskId) && scopedTaskIds.Contains(x.ProjectTaskId) && scopedTaskIds.Contains(x.PrerequisiteTaskId))
                        .Select(x => new AssistantDependencyContext(taskNames[x.ProjectTaskId], taskNames[x.PrerequisiteTaskId])).ToArray();
                    var history = _activeAtlasConversationId is Guid historyConversationId && await _atlasConversationStore.GetAsync(historyConversationId) is { } conversation ? conversation.Turns : [];
                    var allReferences = await _referenceStore.GetAllAsync();
                    var projectNames = scopedProjects.ToDictionary(x => x.Id, x => x.Name);
                    var referenceContext = allReferences.Where(x => projectNames.ContainsKey(x.ProjectId)).Select(x => new AssistantReferenceContext(projectNames[x.ProjectId], x.FileName, x.Category, x.Notes, x.TaskId is Guid taskId && taskNames.TryGetValue(taskId, out var linkedTask) ? linkedTask : null)).ToArray();
                    var request = new AssistantRequest(command, DateTimeOffset.Now, AssistantCapability.ReadProjects | AssistantCapability.ReadTasks, taskContext, projectContext, history, stageContext, dependencyContext, referenceContext, GetAtlasResponseLanguage(command));
                    var activeCount = taskContext.Count(t => !t.Status.Equals("Completed", StringComparison.OrdinalIgnoreCase) && !t.Status.Equals("Cancelled", StringComparison.OrdinalIgnoreCase));
                    var overdueCount = taskContext.Count(t => t.DueAt is not null && t.DueAt < request.RequestedAt && !t.Status.Equals("Completed", StringComparison.OrdinalIgnoreCase) && !t.Status.Equals("Cancelled", StringComparison.OrdinalIgnoreCase));
                    var priorityCount = taskContext.Count(t => (t.Priority.Equals("High", StringComparison.OrdinalIgnoreCase) || t.Priority.Equals("Urgent", StringComparison.OrdinalIgnoreCase)) && !t.Status.Equals("Completed", StringComparison.OrdinalIgnoreCase) && !t.Status.Equals("Cancelled", StringComparison.OrdinalIgnoreCase));
                    var completedStages = stageContext.Count(t => t.Status.Equals("Completed", StringComparison.OrdinalIgnoreCase));
                    AtlasAnalyticsPanel.Visibility = Visibility.Collapsed;
                    var analyticalReply = AtlasProjectAnalyst.TryAnalyze(request);
                    AtlasInsightPanel.Visibility = Visibility.Collapsed;
                    if (analyticalReply is not null)
                    {
                        AtlasAnalyticsPanel.Visibility = Visibility.Visible;
                        AtlasInsightPanel.Visibility = Visibility.Visible;
                        RenderAtlasInsights(scopedTasks, stageContext, dependencyContext, request.RequestedAt);
                        AtlasAnalyticsScope.Text = _atlasSelectedProjectId is Guid ? L("Выбранный проект") : L("Все проекты");
                        AtlasMetricActive.Text = activeCount.ToString(); AtlasMetricOverdue.Text = overdueCount.ToString(); AtlasMetricPriority.Text = priorityCount.ToString(); AtlasMetricStages.Text = stageContext.Count.ToString();
                        AtlasPriorityBar.Value = activeCount == 0 ? 0 : priorityCount * 100.0 / activeCount;
                        AtlasPriorityCaption.Text = $"{priorityCount} из {activeCount} активных задач";
                        AtlasStageBar.Value = stageContext.Count == 0 ? 0 : completedStages * 100.0 / stageContext.Count;
                        AtlasStageCaption.Text = $"{completedStages} из {stageContext.Count} завершено";
                        if (_languageInitialized) ApplyLanguageToVisualTree();
                    }
                    AssistantProviderResponse reply;
                    if (DaylineResponse.Visibility == Visibility.Visible && !string.IsNullOrWhiteSpace(DaylineResponse.Text))
                    {
                        var greeting = DaylineResponse.Text;
                        ClearAtlasTranscript();
                        AddAtlasMessageCard("Атлас", greeting);
                    }
                    var userCard = AddAtlasMessageCard("Ты", command);
                    var assistantCard = AddAtlasMessageCard("Атлас", "");
                    AssistantChatScroll.UpdateLayout();
                    AssistantChatScroll.ChangeView(null, AssistantChatScroll.ScrollableHeight, null, true);
                    if (analyticalReply is not null)
                    {
                        reply = new AssistantProviderResponse(true, analyticalReply);
                        RenderAtlasMarkdown(assistantCard, reply.Message);
                    }
                    else
                    {
                        AtlasAnalyticsPanel.Visibility = Visibility.Collapsed;
                        var assistantText = new StringBuilder();
                        var uiDispatcher = DispatcherQueue;
                        var streamingRun = new Microsoft.UI.Xaml.Documents.Run();
                        var streamingParagraph = new Microsoft.UI.Xaml.Documents.Paragraph();
                        streamingParagraph.Inlines.Add(streamingRun);
                        assistantCard.Blocks.Clear();
                        assistantCard.Blocks.Add(streamingParagraph);
                        var lastUiUpdate = 0L;
                        var updateQueued = 0;
                        reply = await provider.RespondStreamingAsync(request, chunk =>
                        {
                            assistantText.Append(chunk);
                            var now = System.Diagnostics.Stopwatch.GetTimestamp();
                            if (now - System.Threading.Volatile.Read(ref lastUiUpdate) < System.Diagnostics.Stopwatch.Frequency / 12 ||
                                System.Threading.Interlocked.Exchange(ref updateQueued, 1) != 0)
                                return Task.CompletedTask;
                            if (!uiDispatcher.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal, () =>
                            {
                                try
                                {
                                    streamingRun.Text = assistantText.ToString();
                                    System.Threading.Interlocked.Exchange(ref lastUiUpdate, System.Diagnostics.Stopwatch.GetTimestamp());
                                }
                                finally { System.Threading.Interlocked.Exchange(ref updateQueued, 0); }
                            }))
                            {
                                System.Threading.Interlocked.Exchange(ref updateQueued, 0);
                                throw new InvalidOperationException("Не удалось передать обновление ответа в UI-поток.");
                            }
                            return Task.CompletedTask;
                        });
                        if (reply.Handled)
                        {
                            var finalRender = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                            if (!uiDispatcher.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal, () =>
                            {
                                try
                                {
                                    RenderAtlasMarkdown(assistantCard, reply.Message);
                                    AssistantChatScroll.ChangeView(null, AssistantChatScroll.ScrollableHeight, null, true);
                                    finalRender.TrySetResult(true);
                                }
                                catch (Exception renderException) { finalRender.TrySetException(renderException); }
                            })) finalRender.TrySetException(new InvalidOperationException("Не удалось завершить отображение ответа Atlas."));
                            await finalRender.Task;
                        }
                        else RenderAtlasMarkdown(assistantCard, reply.Message);
                    }
                    // Release the composer as soon as the model has finished. Conversation persistence/list refresh must not leave the send button in a permanent Thinking state.
                    RestoreAtlasComposerState();
                    if (reply.Handled && _activeAtlasConversationId is Guid savedConversationId)
                    {
                        try { await _atlasConversationStore.AppendExchangeAsync(savedConversationId, command, reply.Message); await RefreshAtlasConversationListAsync(); }
                        catch (Exception persistenceException) { System.Diagnostics.Debug.WriteLine($"Atlas conversation persistence failed: {persistenceException}"); }
                    }
                    AssistantModeLabel.Text = reply.Handled ? "LOCAL AI" : "BASIC";
                    AssistantProviderStatus.Text = reply.Handled ? L("Ответ получен от локальной модели. Данные остались на этом компьютере.") : L("Локальная модель недоступна. Atlas Basic продолжает работать.");
                    if (!reply.Handled)
                        RenderAtlasMarkdown(assistantCard, (reply.Message ?? string.Empty) + "\n\n" + L("Можешь переключиться на Atlas Basic в настройках."));
                    DaylineCommandInput.Text = "";
                    AssistantChatScroll.UpdateLayout();
                    AssistantChatScroll.ChangeView(null, AssistantChatScroll.ScrollableHeight, null, true);
                    return;
                }
                DaylineResponse.Text = L("Можешь спросить «что у меня сегодня?», «покажи просроченные», попросить «перенеси купить на завтра», «заверши купить», «добавь задачу купить продукты завтра в 12:00» или сказать «я не успеваю».");

            }

        }

        catch (Exception ex)

        {

            DaylineResponse.Text = $"Не получилось выполнить команду Atlas: {ex.Message}";

        }

        finally
        {
            RestoreAtlasComposerState();

            DaylineCommandInput.Focus(FocusState.Programmatic);
            if (_languageInitialized) ApplyLanguageToVisualTree();

        }

    }





    private string GetAtlasResponseLanguage(string message)
    {
        var latin = 0;
        var cyrillic = 0;
        foreach (var ch in message ?? string.Empty)
        {
            if ((ch >= 'A' && ch <= 'Z') || (ch >= 'a' && ch <= 'z')) latin++;
            else if ((ch >= '\u0410' && ch <= '\u042F') || (ch >= '\u0430' && ch <= '\u044F') || ch is '\u0401' or '\u0451') cyrillic++;
        }
        if (latin > cyrillic) return "en";
        if (cyrillic > latin) return "ru";
        return _uiLanguage;
    }}
