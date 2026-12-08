namespace Lunora.Dayline.Core;

public sealed record ProjectPlanItem(DaylineTask Task, int Order, string Reason, DateTimeOffset? SuggestedDueAt, string? BlockedBy);

/// <summary>Builds a deterministic, read-only project execution sequence from stages, dependencies and deadlines.</summary>
public static class AtlasProjectPlanner
{
    public static IReadOnlyList<ProjectPlanItem> Build(string project, IReadOnlyList<DaylineTask> allTasks,
        IReadOnlyList<ProjectStage> stages, IReadOnlyList<TaskDependency> dependencies, DateTimeOffset now)
    {
        var tasks = allTasks.Where(t => string.Equals(t.Project, project, StringComparison.OrdinalIgnoreCase)
            && t.Status is not TaskStatus.Completed and not TaskStatus.Cancelled).ToDictionary(t => t.Id);
        var stageOrder = stages.OrderBy(s => s.SortOrder).Select((s, i) => (s.Id, i)).ToDictionary(x => x.Id, x => x.i);
        var incoming = tasks.Keys.ToDictionary(id => id, _ => new HashSet<Guid>());
        var outgoing = tasks.Keys.ToDictionary(id => id, _ => new List<Guid>());
        foreach (var edge in dependencies.Where(d => tasks.ContainsKey(d.ProjectTaskId) && tasks.ContainsKey(d.PrerequisiteTaskId)))
        {
            incoming[edge.ProjectTaskId].Add(edge.PrerequisiteTaskId);
            outgoing[edge.PrerequisiteTaskId].Add(edge.ProjectTaskId);
        }
        var ready = tasks.Keys.Where(id => incoming[id].Count == 0).ToList();
        var ordered = new List<Guid>();
        int Compare(Guid a, Guid b)
        {
            var x = tasks[a]; var y = tasks[b];
            var c = (x.StageId is Guid xs && stageOrder.TryGetValue(xs, out var xo) ? xo : int.MaxValue)
                .CompareTo(y.StageId is Guid ys && stageOrder.TryGetValue(ys, out var yo) ? yo : int.MaxValue);
            if (c != 0) return c;
            c = y.Priority.CompareTo(x.Priority); if (c != 0) return c;
            c = Nullable.Compare(x.DueAt, y.DueAt); return c != 0 ? c : string.Compare(x.Title, y.Title, StringComparison.OrdinalIgnoreCase);
        }
        while (ready.Count > 0)
        {
            ready.Sort(Compare); var id = ready[0]; ready.RemoveAt(0); ordered.Add(id);
            foreach (var next in outgoing[id]) { incoming[next].Remove(id); if (incoming[next].Count == 0) ready.Add(next); }
        }
        // DependencyStore prevents cycles. Keep a defensive deterministic tail if imported data is malformed.
        ordered.AddRange(tasks.Keys.Except(ordered).OrderBy(id => tasks[id].DueAt).ThenBy(id => tasks[id].Title));
        var result = new List<ProjectPlanItem>();
        for (var i = 0; i < ordered.Count; i++)
        {
            var task = tasks[ordered[i]];
            var blockers = dependencies.Where(d => d.ProjectTaskId == task.Id)
                .Select(d => allTasks.FirstOrDefault(t => t.Id == d.PrerequisiteTaskId))
                .Where(t => t is not null && t.Status is not TaskStatus.Completed and not TaskStatus.Cancelled)
                .Select(t => t!.Title).ToArray();
            var overdue = task.DueAt is not null && task.DueAt < now;
            var suggested = overdue && task.DueAt is DateTimeOffset dueAt ? NextWorkday(now, dueAt.ToLocalTime().TimeOfDay) : (DateTimeOffset?)null;
            var reason = blockers.Length > 0 ? "Сначала завершить зависимости" : overdue ? "Срок просрочен" : task.Priority is TaskPriority.Urgent or TaskPriority.High ? "Высокий приоритет" : "Очередность по этапу и сроку";
            result.Add(new ProjectPlanItem(task, i + 1, reason, suggested, blockers.Length > 0 ? string.Join(", ", blockers) : null));
        }
        return result;
    }

    public static IReadOnlyList<string> Audit(string project, IReadOnlyList<DaylineTask> allTasks,
        IReadOnlyList<ProjectStage> stages, IReadOnlyList<TaskDependency> dependencies, DateTimeOffset? now = null)
    {
        var projectTasks = allTasks.Where(t => string.Equals(t.Project, project, StringComparison.OrdinalIgnoreCase)).ToArray();
        var stageMap = stages.ToDictionary(s => s.Id);
        var warnings = new List<string>();
        var auditNow = now ?? DateTimeOffset.Now;
        foreach (var task in projectTasks.Where(t => t.Status is not TaskStatus.Completed and not TaskStatus.Cancelled))
        {
            if (task.DueAt is DateTimeOffset overdueAt && overdueAt < auditNow)
                warnings.Add($"«{task.Title}» просрочена: срок был {overdueAt.ToLocalTime():dd.MM.yyyy HH:mm}.");
            if (task.StageId is null) warnings.Add($"«{task.Title}» не привязана к этапу.");
            else if (!stageMap.TryGetValue(task.StageId.Value, out var stage)) warnings.Add($"«{task.Title}» ссылается на отсутствующий этап.");
            else if (task.DueAt is DateTimeOffset due)
            {
                var date = DateOnly.FromDateTime(due.LocalDateTime);
                if (stage.StartsOn is DateOnly start && date < start) warnings.Add($"«{task.Title}» назначена раньше начала этапа «{stage.Name}».");
                if (stage.EndsOn is DateOnly end && date > end) warnings.Add($"«{task.Title}» выходит за конец этапа «{stage.Name}».");
            }
        }
        var byId = projectTasks.ToDictionary(t => t.Id);
        foreach (var edge in dependencies.Where(d => byId.ContainsKey(d.ProjectTaskId) && byId.ContainsKey(d.PrerequisiteTaskId)))
        {
            var task = byId[edge.ProjectTaskId]; var prerequisite = byId[edge.PrerequisiteTaskId];
            if (prerequisite.Status is TaskStatus.Completed or TaskStatus.Cancelled) continue;
            if (task.DueAt is DateTimeOffset due && prerequisite.DueAt is DateTimeOffset prerequisiteDue && due < prerequisiteDue)
                warnings.Add($"Срок «{task.Title}» раньше срока предварительной задачи «{prerequisite.Title}».");
        }
        return warnings.Distinct(StringComparer.Ordinal).ToArray();
    }
    public sealed record StageScenario(string Name, int ActiveTasks, int CompletedTasks, int MissingEstimates, int EstimatedMinutes, DateOnly? StartsOn, DateOnly? EndsOn, IReadOnlyList<string> Risks);
    public sealed record TaskScenario(Guid TaskId, string Title, int Order, string Stage, int? EstimateMinutes, DateTimeOffset? DueAt, DateTimeOffset? PlannedStart, DateTimeOffset? PlannedFinish, string Status, string? BlockedBy, bool IsCritical);
    public sealed record ProjectExecutionScenario(string Project, DateTimeOffset GeneratedAt, TimeOnly WorkdayStart, TimeOnly WorkdayEnd, int ActiveTasks, int CompletedTasks, int MissingEstimates, int TotalEstimatedMinutes, int CriticalPathMinutes, DateTimeOffset? ForecastFinish, bool IsForecastComplete, IReadOnlyList<StageScenario> Stages, IReadOnlyList<TaskScenario> Tasks, IReadOnlyList<string> Risks);

    public sealed record ProjectScenarioComparison(ProjectExecutionScenario Baseline, ProjectExecutionScenario Accelerated, ProjectExecutionScenario LimitedAvailability);

    /// <summary>Compares read-only forecasts under explicit daily-availability assumptions.</summary>
    public static ProjectScenarioComparison CompareScenarios(string project, IReadOnlyList<DaylineTask> allTasks,
        IReadOnlyList<ProjectStage> stages, IReadOnlyList<TaskDependency> dependencies, DateTimeOffset now,
        TimeOnly workdayStart, TimeOnly workdayEnd)
    {
        if (workdayEnd <= workdayStart) throw new ArgumentException("Workday end must be after start.");
        var baseline = BuildScenario(project, allTasks, stages, dependencies, now, workdayStart, workdayEnd);
        var acceleratedEnd = workdayEnd.AddHours(2);
        if (acceleratedEnd <= workdayEnd || acceleratedEnd > new TimeOnly(23, 59)) acceleratedEnd = new TimeOnly(23, 59);
        var accelerated = BuildScenario(project, allTasks, stages, dependencies, now, workdayStart, acceleratedEnd);
        var baselineMinutes = (int)(workdayEnd - workdayStart).TotalMinutes;
        var limitedMinutes = Math.Max(240, baselineMinutes - 120);
        var limitedEnd = workdayStart.AddMinutes(limitedMinutes);
        if (limitedEnd <= workdayStart || limitedEnd > new TimeOnly(23, 59)) limitedEnd = new TimeOnly(23, 59);
        var limited = BuildScenario(project, allTasks, stages, dependencies, now, workdayStart, limitedEnd);
        return new ProjectScenarioComparison(baseline, accelerated, limited);
    }
    public static ProjectExecutionScenario BuildScenario(string project, IReadOnlyList<DaylineTask> allTasks,
        IReadOnlyList<ProjectStage> stages, IReadOnlyList<TaskDependency> dependencies, DateTimeOffset now,
        TimeOnly workdayStart, TimeOnly workdayEnd)
    {
        if (workdayEnd <= workdayStart) throw new ArgumentException("Workday end must be after start.");
        var projectTasks = allTasks.Where(t => string.Equals(t.Project, project, StringComparison.OrdinalIgnoreCase)).ToArray();
        var active = projectTasks.Where(t => t.Status is not TaskStatus.Completed and not TaskStatus.Cancelled).ToArray();
        var basePlan = Build(project, allTasks, stages, dependencies, now);
        var stageMap = stages.ToDictionary(s => s.Id);
        var stageNames = stages.OrderBy(s => s.SortOrder).ToDictionary(s => s.Id, s => s.Name);
        var activeIds = active.Select(t => t.Id).ToHashSet();
        var edges = dependencies.Where(d => activeIds.Contains(d.ProjectTaskId) && activeIds.Contains(d.PrerequisiteTaskId)).ToArray();
        var byId = active.ToDictionary(t => t.Id);
        var longest = active.ToDictionary(t => t.Id, _ => 0);
        var critical = new HashSet<Guid>();
        foreach (var item in basePlan)
        {
            var predecessor = edges.Where(e => e.ProjectTaskId == item.Task.Id).Select(e => longest[e.PrerequisiteTaskId]).DefaultIfEmpty(0).Max();
            longest[item.Task.Id] = predecessor + (item.Task.EstimateMinutes ?? 0);
        }
        var criticalPath = longest.Values.DefaultIfEmpty(0).Max();
        if (criticalPath > 0)
        {
            var cursor = longest.OrderByDescending(x => x.Value).First().Key;
            while (critical.Add(cursor))
            {
                var previous = edges.Where(e => e.ProjectTaskId == cursor).Select(e => e.PrerequisiteTaskId).Where(id => longest[id] == longest[cursor] - (byId[cursor].EstimateMinutes ?? 0)).OrderBy(id => id).FirstOrDefault();
                if (previous == Guid.Empty) break;
                cursor = previous;
            }
        }
        var minutesPerDay = (int)(workdayEnd - workdayStart).TotalMinutes;
        var cursorTime = now.ToLocalTime();
        var cursorDate = DateOnly.FromDateTime(cursorTime.DateTime);
        if (cursorDate.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
            cursorTime = At(NextBusinessDate(cursorDate), workdayStart);
        else if (TimeOnly.FromDateTime(cursorTime.DateTime) < workdayStart)
            cursorTime = At(cursorDate, workdayStart);
        else if (TimeOnly.FromDateTime(cursorTime.DateTime) >= workdayEnd)
            cursorTime = At(NextBusinessDate(cursorDate), workdayStart);
        DateTimeOffset? Schedule(int minutes)
        {
            if (minutes <= 0) return cursorTime;
            var start = cursorTime;
            var remaining = minutes;
            while (remaining > 0)
            {
                var date = DateOnly.FromDateTime(cursorTime.DateTime);
                if (date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) { cursorTime = At(NextBusinessDate(date), workdayStart); continue; }
                var end = At(date, workdayEnd);
                if (cursorTime >= end) { cursorTime = At(NextBusinessDate(date), workdayStart); continue; }
                var available = (int)(end - cursorTime).TotalMinutes;
                var used = Math.Min(remaining, available);
                cursorTime = cursorTime.AddMinutes(used); remaining -= used;
                if (remaining > 0) cursorTime = At(NextBusinessDate(date), workdayStart);
            }
            var finish = cursorTime;
            cursorTime = finish;
            return finish;
        }
        var taskResults = new List<TaskScenario>();
        foreach (var item in basePlan)
        {
            var task = item.Task;
            DateTimeOffset? start = null; DateTimeOffset? finish = null;
            if (task.EstimateMinutes is int estimate && estimate > 0)
            {
                start = cursorTime;
                finish = Schedule(estimate);
            }
            taskResults.Add(new TaskScenario(task.Id, task.Title, item.Order,
                task.StageId is Guid stageId && stageNames.TryGetValue(stageId, out var stageName) ? stageName : "Без этапа",
                task.EstimateMinutes, task.DueAt, start, finish, task.Status.ToString(), item.BlockedBy, critical.Contains(task.Id)));
        }
        var stageResults = stages.OrderBy(s => s.SortOrder).Select(stage =>
        {
            var members = projectTasks.Where(t => t.StageId == stage.Id).ToArray();
            var open = members.Where(t => t.Status is not TaskStatus.Completed and not TaskStatus.Cancelled).ToArray();
            var risks = new List<string>();
            if (stage.EndsOn is DateOnly end && open.Any(t => t.DueAt is DateTimeOffset due && DateOnly.FromDateTime(due.LocalDateTime) > end)) risks.Add("Есть задачи со сроком позже завершения этапа.");
            if (open.Any(t => t.EstimateMinutes is null)) risks.Add("У части задач нет оценки трудоёмкости.");
            if (stage.StartsOn is DateOnly start && stage.EndsOn is DateOnly finish && finish < start) risks.Add("Некорректный диапазон дат этапа.");
            return new StageScenario(stage.Name, open.Length, members.Count(t => t.Status == TaskStatus.Completed), open.Count(t => t.EstimateMinutes is null), open.Sum(t => t.EstimateMinutes ?? 0), stage.StartsOn, stage.EndsOn, risks);
        }).ToArray();
        var allHaveEstimates = active.All(t => t.EstimateMinutes is > 0);
        var total = active.Sum(t => t.EstimateMinutes ?? 0);
        var risksAll = Audit(project, allTasks, stages, dependencies, now).ToList();
        if (active.Any(t => t.EstimateMinutes is null)) risksAll.Add($"У {active.Count(t => t.EstimateMinutes is null)} активных задач нет оценки. Прогноз срока является нижней границей.");
        if (active.Any(t => t.StageId is null)) risksAll.Add("Есть задачи без этапа. Они включены в общую очередь, но не входят в сводку этапов.");
        if (active.Length > 0 && stages.Count == 0) risksAll.Add("У проекта пока нет этапов. Прогноз рассчитан по зависимостям и приоритетам.");
        return new ProjectExecutionScenario(project, now, workdayStart, workdayEnd, active.Length, projectTasks.Count(t => t.Status == TaskStatus.Completed), active.Count(t => t.EstimateMinutes is null), total, criticalPath, active.Length == 0 || !allHaveEstimates ? null : cursorTime, allHaveEstimates, stageResults, taskResults, risksAll.Distinct().ToArray());

        DateTimeOffset At(DateOnly date, TimeOnly time) { var local = date.ToDateTime(time); return new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local)); }
        DateOnly NextBusinessDate(DateOnly date) { var next = date.AddDays(1); while (next.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) next = next.AddDays(1); return next; }
    }
    private static DateTimeOffset NextWorkday(DateTimeOffset now, TimeSpan time)
    {
        var date = DateOnly.FromDateTime(now.LocalDateTime).AddDays(1);
        while (date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) date = date.AddDays(1);
        var local = date.ToDateTime(TimeOnly.FromTimeSpan(time));
        return new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local));
    }
}