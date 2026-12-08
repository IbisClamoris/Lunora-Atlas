namespace Lunora.Dayline.Core;

/// <summary>Deterministic project-risk analysis. It reports only signals supported by Atlas data.</summary>
public static class AtlasProjectAnalyst
{
    public static string? TryAnalyze(AssistantRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var message = request.Message.Trim().ToLowerInvariant();
        // Conversational memory questions must reach the assistant model, not the deterministic analytics shortcut.
        if (message.Contains("\u0432\u0441\u043f\u043e\u043c\u043d\u0438") ||
            message.Contains("\u043e\u0431\u0441\u0443\u0436\u0434\u0430\u043b") ||
            message.Contains("\u0434\u043e \u043f\u0435\u0440\u0435\u0437\u0430\u043f\u0443\u0441\u043a") ||
            message.Contains("\u0438\u0441\u0442\u043e\u0440\u0438\u044e") ||
            message.Contains("\u043f\u0440\u0435\u0434\u044b\u0434\u0443\u0449") ||
            message.Contains("\u043f\u0435\u0440\u0435\u0447\u0438\u0441\u043b\u0438")) return null;
        var wantsRisk = Has(message, "риск", "риски", "проблем", "узкие места", "что мешает", "что тормозит", "где отстаём", "где отстаем", "под угрозой");
        var wantsWorkload = Has(message, "перегруж", "нагрузк", "загружен", "распределен", "распределён", "баланс задач");
        var wantsDeadline = Has(message, "срок", "дедлайн", "успеть", "просроч", "опаздыва", "отставан", "горят");
        var wantsStage = Has(message, "этап", "этапы", "прогресс", "стадия", "статус проекта");
        if (!wantsRisk && !wantsWorkload && !wantsDeadline && !wantsStage) return null;

        var tasks = (request.Tasks ?? []).Where(x => !IsClosed(x.Status)).ToArray();
        var now = request.RequestedAt;
        var overdue = tasks.Where(x => x.DueAt is not null && x.DueAt < now).OrderBy(x => x.DueAt).ToArray();
        var urgent = tasks.Where(x => IsHigh(x.Priority)).ToArray();
        var noDeadline = tasks.Where(x => IsHigh(x.Priority) && x.DueAt is null).ToArray();
        var blocked = (request.Dependencies ?? []).Where(d => tasks.Any(t => Same(t.Title, d.Task)) && tasks.Any(t => Same(t.Title, d.Prerequisite))).ToArray();
        var stageRisks = (request.Stages ?? []).Where(s => s.EndsOn is not null && s.EndsOn < DateOnly.FromDateTime(now.LocalDateTime) && !s.Status.Equals("Completed", StringComparison.OrdinalIgnoreCase)).ToArray();
        var lines = new List<string>();

        if (wantsDeadline || wantsRisk)
        {
            lines.Add($"Просроченные задачи: {overdue.Length}.");
            lines.Add($"Задачи высокого и срочного приоритета: {urgent.Length}, из них без срока: {noDeadline.Length}.");
            if (overdue.Length > 0) lines.Add("В первую очередь проверь: " + string.Join(", ", overdue.Take(5).Select(x => $"«{x.Title}»")) + ".");
            if (noDeadline.Length > 0) lines.Add("Для важных задач без дедлайна стоит назначить реальные сроки: " + string.Join(", ", noDeadline.Take(5).Select(x => $"«{x.Title}»")) + ".");
            if (overdue.Length == 0 && noDeadline.Length == 0) lines.Add("По текущим срокам явных просрочек и важных задач без дедлайна нет.");
        }
        if (wantsWorkload)
        {
            var byProject = tasks.GroupBy(x => string.IsNullOrWhiteSpace(x.Project) ? "Без проекта" : x.Project!).OrderByDescending(g => g.Count()).ToArray();
            var estimatedMinutes = tasks.Where(x => x.EstimateMinutes is not null).Sum(x => Math.Max(0, x.EstimateMinutes!.Value));
            var missingEstimateCount = tasks.Count(x => x.EstimateMinutes is null);
            lines.Add($"Активных задач: {tasks.Length}; оценка задач с указанной трудоёмкостью: {estimatedMinutes / 60.0:0.#} ч; без оценки: {missingEstimateCount}.");
            if (byProject.Length > 0) lines.Add("Распределение: " + string.Join("; ", byProject.Take(6).Select(g => $"{g.Key} · {g.Count()}")) + ".");
            var owners = tasks.Where(x => !string.IsNullOrWhiteSpace(x.Assignee)).GroupBy(x => x.Assignee!).OrderByDescending(g => g.Count()).ToArray();
            if (owners.Length > 0) lines.Add("По исполнителям: " + string.Join("; ", owners.Select(g => $"{g.Key} · {g.Count()}")) + ".");
        }
        if (wantsRisk)
        {
            lines.Add($"Незавершённых зависимостей между активными задачами: {blocked.Length}.");
            if (blocked.Length > 0)
            {
                lines.Add("Проверь последовательность: " + string.Join("; ", blocked.Take(4).Select(x => $"«{x.Task}» зависит от «{x.Prerequisite}»")) + ".");
                var activeTitles = tasks.Select(x => x.Title).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                var graph = activeTitles.ToDictionary(x => x, _ => new List<string>(), StringComparer.OrdinalIgnoreCase);
                foreach (var dependency in blocked)
                    if (graph.TryGetValue(dependency.Prerequisite, out var downstream) && !downstream.Contains(dependency.Task, StringComparer.OrdinalIgnoreCase))
                        downstream.Add(dependency.Task);
                var visiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var memo = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
                var hasCycle = false;
                string[] LongestPath(string title)
                {
                    if (memo.TryGetValue(title, out var cached)) return cached;
                    if (!visiting.Add(title)) { hasCycle = true; return [title]; }
                    var best = new[] { title };
                    foreach (var next in graph[title])
                    {
                        if (visiting.Contains(next)) { hasCycle = true; continue; }
                        var candidate = new[] { title }.Concat(LongestPath(next)).ToArray();
                        if (candidate.Length > best.Length) best = candidate;
                    }
                    visiting.Remove(title);
                    memo[title] = best;
                    return best;
                }
                var longest = activeTitles.Select(LongestPath).OrderByDescending(x => x.Length).FirstOrDefault() ?? [];
                if (longest.Length > 1)
                    lines.Add($"Самая длинная цепочка влияния: {string.Join(" → ", longest)} ({longest.Length - 1} перехода). Задержка ранней задачи может затронуть все последующие задачи этой цепочки; величину сдвига сроков без оценок и календаря рассчитать нельзя.");

                var impact = activeTitles.Select(title =>
                {
                    var reached = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var pending = new Stack<string>(graph[title]);
                    while (pending.Count > 0)
                    {
                        var current = pending.Pop();
                        if (!reached.Add(current)) continue;
                        if (graph.TryGetValue(current, out var next))
                            foreach (var item in next) pending.Push(item);
                    }
                    return (Title: title, Reached: reached);
                }).OrderByDescending(x => x.Reached.Count).FirstOrDefault();

                if (impact.Reached is { Count: > 0 })
                {
                    var affected = activeTitles.Where(impact.Reached.Contains).ToArray();
                    lines.Add($"Ключевая точка влияния: «{impact.Title}». От неё по цепочке зависят {affected.Length} задач: {string.Join(", ", affected.Select(x => $"«{x}»"))}.");
                    lines.Add($"Первым делом проверь фактический статус и готовность задачи «{impact.Title}»: это даст максимальный эффект для контроля зависимостей. Уверенность высокая в самой структуре цепочки, поскольку она следует из явно заданных связей; фактическая вероятность задержки не определена.");
                }
                if (hasCycle) lines.Add("В зависимостях обнаружен цикл. Его нужно устранить: порядок выполнения неоднозначен.");
            }
            lines.Add($"Этапов с прошедшей датой окончания, но не отмеченных завершёнными: {stageRisks.Length}.");
            if (stageRisks.Length > 0) lines.Add("Требуют проверки: " + string.Join(", ", stageRisks.Take(5).Select(x => $"{x.Project} / {x.Name}")) + ".");
        }
        if (wantsStage)
        {
            var stages = request.Stages ?? [];
            lines.Add($"Этапов в данных: {stages.Count}; активных: {stages.Count(x => x.Status.Equals("Active", StringComparison.OrdinalIgnoreCase))}; завершённых: {stages.Count(x => x.Status.Equals("Completed", StringComparison.OrdinalIgnoreCase))}.");
            if (stages.Count == 0) lines.Add("Этапы проектов пока не переданы в контекст.");
        }
        lines.Add("Это сигналы по заполненным данным, а не прогноз: пустые сроки и оценки могут скрывать реальные риски.");
        return string.Join("\n", lines);
    }

    private static bool Has(string value, params string[] terms) => terms.Any(value.Contains);
    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    private static bool IsClosed(string status) => status.Equals("Completed", StringComparison.OrdinalIgnoreCase) || status.Equals("Cancelled", StringComparison.OrdinalIgnoreCase);
    private static bool IsHigh(string priority) => priority.Equals("High", StringComparison.OrdinalIgnoreCase) || priority.Equals("Urgent", StringComparison.OrdinalIgnoreCase);
}