namespace Lunora.Dayline.Core;

public enum TaskStatus { Inbox, Planned, InProgress, Completed, Cancelled }
public enum TaskPriority { Low, Normal, High, Urgent }

public sealed record DaylineTask(
    Guid Id, string Title, string? Notes, DateTimeOffset? DueAt,
    int? EstimateMinutes, TaskPriority Priority, TaskStatus Status,
    string? Project, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid? StageId = null, DateTimeOffset? StartsAt = null, DateTimeOffset? EndsAt = null, string? Assignee = null, int? ActualMinutes = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsCompleted => Status == TaskStatus.Completed;
    [System.Text.Json.Serialization.JsonIgnore]
    public string DetailsLabel
    {
        get
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(Project)) parts.Add(Project);
            if (DueAt is not null) parts.Add($"Срок: {DueAt.Value.ToLocalTime():dd.MM.yyyy HH:mm}");
            if (EstimateMinutes is not null) parts.Add(EstimateMinutes.Value >= 60
                ? $"Оценка: {EstimateMinutes.Value / 60} ч {EstimateMinutes.Value % 60} мин"
                : $"Оценка: {EstimateMinutes.Value} мин");
            return string.Join("  ·  ", parts);
        }
    }

    [System.Text.Json.Serialization.JsonIgnore]
    public string NotesLabel => Notes?.Trim() ?? "";

    [System.Text.Json.Serialization.JsonIgnore]
    public string OverdueLabel => Status != TaskStatus.Completed && DueAt is not null && DueAt.Value < DateTimeOffset.Now
        ? "Срок просрочен"
        : "";

    [System.Text.Json.Serialization.JsonIgnore]
    public string PriorityLabel => Priority switch
    {
        TaskPriority.Low => "Низкий приоритет",
        TaskPriority.Normal => "Обычный приоритет",
        TaskPriority.High => "Высокий приоритет",
        TaskPriority.Urgent => "Срочно",
        _ => "Обычный приоритет"
    };

    [System.Text.Json.Serialization.JsonIgnore]
    public string StatusLabel => Status switch
    {
        TaskStatus.Inbox => "Входящая",
        TaskStatus.Planned => "Запланирована",
        TaskStatus.InProgress => "В работе",
        TaskStatus.Completed => "Выполнена",
        TaskStatus.Cancelled => "Отменена",
        _ => "Входящая"
    };
}

public sealed record CreateTaskRequest(
    string Title, string? Notes = null, DateTimeOffset? DueAt = null,
    int? EstimateMinutes = null, TaskPriority Priority = TaskPriority.Normal,
    string? Project = null, Guid? StageId = null, DateTimeOffset? StartsAt = null, DateTimeOffset? EndsAt = null, string? Assignee = null, int? ActualMinutes = null);

public sealed record UpdateTaskRequest(
    string? Title = null, string? Notes = null, DateTimeOffset? DueAt = null,
    int? EstimateMinutes = null, TaskPriority? Priority = null,
    TaskStatus? Status = null, string? Project = null, bool ClearDueAt = false, bool ClearEstimateMinutes = false, bool ClearProject = false, Guid? StageId = null, bool ClearStageId = false, DateTimeOffset? StartsAt = null, DateTimeOffset? EndsAt = null, bool ClearStartsAt = false, bool ClearEndsAt = false, string? Assignee = null, bool ClearAssignee = false, int? ActualMinutes = null, bool ClearActualMinutes = false);

public sealed record DayPlan(DateOnly Date, IReadOnlyList<DaylineTask> Tasks, int TotalEstimatedMinutes, int CompletedCount);
