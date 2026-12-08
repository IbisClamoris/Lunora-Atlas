namespace Lunora.Dayline.Core;

public static class AssistantContextResponder
{
    public static string? TryRespond(string message, IReadOnlyList<DaylineTask> tasks, IReadOnlyList<AtlasProject> projects, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(tasks); ArgumentNullException.ThrowIfNull(projects);
        var query = Normalize(message);
        if (query.Length == 0) return null;
        if (ContainsAny(query, "что ты умеешь", "что умеешь", "твои возможности", "чем ты можешь помочь", "что можешь делать", "расскажи о себе", "кто ты"))
            return BuildCapabilitiesAnswer();
        if (ContainsAny(query, "какие проекты", "какие у меня проекты", "список проектов", "мои проекты", "покажи проекты")) return BuildProjectOverview(projects, tasks);
        if (ContainsAny(query, "что горит", "самое срочное", "срочные задачи", "что требует внимания", "приоритетные задачи")) return BuildAttentionSummary(tasks, now);
        if (ContainsAny(query, "общая нагрузка", "сколько задач", "моя нагрузка", "загруженность")) return BuildWorkloadSummary(tasks, projects, now);
        var project = FindProjectMention(query, projects);
        if (project is not null && ContainsAny(query, "задач", "дела", "работы", "что по", "статус", "прогресс", "расскажи", "сводка", "состояние"))
            return BuildProjectSummary(project, tasks, now);
        return null;
    }

    private static string BuildCapabilitiesAnswer() =>
        "Я Атлас, помощник Lunora Atlas. Вот что я действительно умею сейчас:\n\n" +
        "• Отвечать по данным Atlas: показывать проекты, сводку по конкретному проекту, срочные и просроченные задачи, общую загрузку.\n" +
        "• Работать с задачами командами: создавать задачу, отмечать её выполненной и переносить на другую дату.\n" +
        "• Перепланировать день и показать, какие задачи не помещаются в рабочее время.\n\n" +
        "Примеры: «Какие у меня проекты?», «Что по Lunora Atlas?», «Что срочное?», «Добавь задачу подготовить релиз завтра в 12:00», «Перенеси отчёт на пятницу», «Заверши проверку», «Я не успеваю».\n\n" +
        "Я пока не редактирую структуру проектов, схемы и вложения по команде и не выполняю произвольные действия в приложении. Если команда меняет задачи, я использую только поддерживаемые сценарии Atlas.";
    private static string BuildProjectOverview(IReadOnlyList<AtlasProject> projects, IReadOnlyList<DaylineTask> tasks)
    {
        if (projects.Count == 0) return "Пока проектов нет.";
        var lines = projects.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).Select(project =>
        {
            var related = ForProject(tasks, project.Name).ToList();
            var active = related.Count(IsOpen);
            var completed = related.Count(x => x.Status == TaskStatus.Completed);
            return $"• {project.Name} — {project.Status}. Задач: {active} активных, {completed} завершено.";
        });
        return projects.Count == 1
            ? "У тебя один проект:\n" + string.Join("\n", lines)
            : $"У тебя {projects.Count} проекта(ов):\n" + string.Join("\n", lines);
    }
    private static string BuildProjectSummary(AtlasProject project, IReadOnlyList<DaylineTask> tasks, DateTimeOffset now)
    {
        var related = ForProject(tasks, project.Name).ToList(); var open = related.Where(IsOpen).ToList();
        var overdue = open.Where(x => x.DueAt is not null && x.DueAt.Value < now).OrderBy(x => x.DueAt).ToList();
        var urgent = open.Where(x => x.Priority is TaskPriority.Urgent or TaskPriority.High).OrderByDescending(x => x.Priority).ThenBy(x => x.DueAt).ToList();
        var lines = new List<string> { $"{project.Name} · {project.Status}", project.Description ?? "Описание не заполнено.", $"Задачи: {open.Count} активных, {related.Count(x => x.Status == TaskStatus.Completed)} завершено, {overdue.Count} просрочено." };
        if (urgent.Count > 0) lines.Add("В первую очередь: " + string.Join("; ", urgent.Take(4).Select(FormatTask)));
        if (overdue.Count > 0) lines.Add("Просрочено: " + string.Join("; ", overdue.Take(4).Select(FormatTask)));
        if (open.Count == 0) lines.Add("Активных задач сейчас нет.");
        else if (urgent.Count == 0 && overdue.Count == 0) lines.Add("Среди активных задач нет высоких приоритетов и просрочек.");
        return string.Join("\n", lines);
    }

    private static string BuildAttentionSummary(IReadOnlyList<DaylineTask> tasks, DateTimeOffset now)
    {
        var active = tasks.Where(IsOpen).ToList();
        var attention = active.Where(x => (x.DueAt is not null && x.DueAt.Value < now) || x.Priority is TaskPriority.Urgent or TaskPriority.High)
            .OrderByDescending(x => x.DueAt is not null && x.DueAt.Value < now).ThenByDescending(x => x.Priority).ThenBy(x => x.DueAt).Take(8).ToList();
        return attention.Count == 0 ? "Сейчас нет просроченных задач и задач с высоким приоритетом. Можно спокойно двигаться по плану." : "Вот что требует внимания:\n" + string.Join("\n", attention.Select(x => "• " + FormatTask(x)));
    }

    private static string BuildWorkloadSummary(IReadOnlyList<DaylineTask> tasks, IReadOnlyList<AtlasProject> projects, DateTimeOffset now)
    {
        var active = tasks.Where(IsOpen).ToList(); var overdue = active.Count(x => x.DueAt is not null && x.DueAt.Value < now); var minutes = active.Sum(x => x.EstimateMinutes ?? 0);
        return $"Сейчас: {active.Count} активных задач в {projects.Count} проектах; {tasks.Count(x => x.Status == TaskStatus.Completed)} завершено; {overdue} просрочено.\nОценка оставшейся работы: {FormatMinutes(minutes)}. Без проекта: {active.Count(x => string.IsNullOrWhiteSpace(x.Project))}.";
    }

    private static IEnumerable<DaylineTask> ForProject(IReadOnlyList<DaylineTask> tasks, string name) => tasks.Where(x => string.Equals(x.Project?.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase));
    private static bool IsOpen(DaylineTask task) => task.Status is not TaskStatus.Completed and not TaskStatus.Cancelled;
    private static string FormatTask(DaylineTask task) => $"{task.Title} ({task.Priority}, {(task.DueAt is null ? "без срока" : task.DueAt.Value.ToLocalTime().ToString("dd.MM HH:mm"))})";
    private static string FormatMinutes(int minutes) => minutes >= 60 ? $"{minutes / 60} ч {minutes % 60} мин" : $"{minutes} мин";
    private static AtlasProject? FindProjectMention(string query, IReadOnlyList<AtlasProject> projects)
    {
        var matches = projects.Where(x => query.Contains(Normalize(x.Name), StringComparison.Ordinal)).ToList();
        return matches.Count == 1 ? matches[0] : null;
    }
    private static bool ContainsAny(string query, params string[] phrases) => phrases.Any(phrase => query.Contains(Normalize(phrase), StringComparison.Ordinal));
    private static string Normalize(string value) => string.Join(' ', new string(value.ToLowerInvariant().Select(ch => char.IsLetterOrDigit(ch) ? ch : ' ').ToArray()).Split(' ', StringSplitOptions.RemoveEmptyEntries));
}
