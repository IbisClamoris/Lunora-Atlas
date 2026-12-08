using System.Text.Json;

namespace Lunora.Dayline.Core;

public sealed record DueDateChange(Guid TaskId, DateTimeOffset? ExpectedDueAt, DateTimeOffset? NewDueAt);

public sealed class TaskStore
{
    private readonly string _filePath;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public TaskStore(string? filePath = null)
    {
        var baseDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lunora", "Dayline");
        Directory.CreateDirectory(baseDir);
        _filePath = filePath ?? Path.Combine(baseDir, "tasks.json");
    }

    public async Task<IReadOnlyList<DaylineTask>> GetAllAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try { return await ReadUnsafeAsync(ct); }
        finally { _gate.Release(); }
    }

    public async Task<DaylineTask> CreateAsync(CreateTaskRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Title)) throw new ArgumentException("Task title is required.");
        if (request.EstimateMinutes is < 1 or > 1440) throw new ArgumentOutOfRangeException(nameof(request.EstimateMinutes));
        if (request.StartsAt is not null && request.EndsAt is not null && request.EndsAt < request.StartsAt)
            throw new ArgumentException("Task end date cannot be earlier than its start date.");
        await _gate.WaitAsync(ct);
        try
        {
            var items = (await ReadUnsafeAsync(ct)).ToList();
            var now = DateTimeOffset.Now;
            var item = new DaylineTask(Guid.NewGuid(), request.Title.Trim(), request.Notes, request.DueAt,
                request.EstimateMinutes, request.Priority, TaskStatus.Inbox, request.Project, now, now, request.StageId, request.StartsAt, request.EndsAt, request.Assignee, request.ActualMinutes);
            items.Add(item);
            await WriteUnsafeAsync(items, ct);
            return item;
        }
        finally { _gate.Release(); }
    }

    public async Task<DaylineTask?> UpdateAsync(Guid id, UpdateTaskRequest request, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var items = (await ReadUnsafeAsync(ct)).ToList();
            var index = items.FindIndex(x => x.Id == id);
            if (index < 0) return null;
            var old = items[index];
            var updated = old with {
                Title = request.Title is null ? old.Title : request.Title.Trim(),
                Notes = request.Notes ?? old.Notes,
                DueAt = request.ClearDueAt ? null : request.DueAt ?? old.DueAt,
                EstimateMinutes = request.ClearEstimateMinutes ? null : request.EstimateMinutes ?? old.EstimateMinutes,
                Priority = request.Priority ?? old.Priority,
                Status = request.Status ?? old.Status,
                Project = request.ClearProject ? null : request.Project ?? old.Project,
                StageId = request.ClearStageId ? null : request.StageId ?? old.StageId,
                StartsAt = request.ClearStartsAt ? null : request.StartsAt ?? old.StartsAt,
                EndsAt = request.ClearEndsAt ? null : request.EndsAt ?? old.EndsAt,
                Assignee = request.ClearAssignee ? null : request.Assignee ?? old.Assignee,
                ActualMinutes = request.ClearActualMinutes ? null : request.ActualMinutes ?? old.ActualMinutes,
                UpdatedAt = DateTimeOffset.Now
            };
            if (string.IsNullOrWhiteSpace(updated.Title)) throw new ArgumentException("Task title is required.");
            if (updated.EstimateMinutes is < 1 or > 1440) throw new ArgumentOutOfRangeException(nameof(request.EstimateMinutes));
            if (updated.ActualMinutes is < 0 or > 100000) throw new ArgumentOutOfRangeException(nameof(request.ActualMinutes));
            if (updated.StartsAt is not null && updated.EndsAt is not null && updated.EndsAt < updated.StartsAt)
                throw new ArgumentException("Task end date cannot be earlier than its start date.");
            items[index] = updated;
            await WriteUnsafeAsync(items, ct);
            return updated;
        }
        finally { _gate.Release(); }
    }

    public async Task<bool> TryUpdateDueDatesAsync(IReadOnlyList<DueDateChange> changes, CancellationToken ct = default)
    {
        if (changes.Count == 0) return true;
        if (changes.Select(x => x.TaskId).Distinct().Count() != changes.Count)
            throw new ArgumentException("Due-date changes must contain unique task IDs.", nameof(changes));
        await _gate.WaitAsync(ct);
        try
        {
            var items = (await ReadUnsafeAsync(ct)).ToList();
            var indexes = new Dictionary<Guid, int>();
            foreach (var change in changes)
            {
                var index = items.FindIndex(x => x.Id == change.TaskId);
                if (index < 0 || items[index].DueAt != change.ExpectedDueAt) return false;
                indexes.Add(change.TaskId, index);
            }
            var now = DateTimeOffset.Now;
            foreach (var change in changes)
            {
                var index = indexes[change.TaskId];
                items[index] = items[index] with { DueAt = change.NewDueAt, UpdatedAt = now };
            }
            await WriteUnsafeAsync(items, ct);
            return true;
        }
        finally { _gate.Release(); }
    }
    public async Task<bool> DeleteAsync(Guid id, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var items = (await ReadUnsafeAsync(ct)).ToList();
            if (items.RemoveAll(x => x.Id == id) != 1) return false;
            await WriteUnsafeAsync(items, ct);
            return true;
        }
        finally { _gate.Release(); }
    }

    public async Task<DayPlan> GetPlanAsync(DateOnly date, CancellationToken ct = default)
    {
        var all = await GetAllAsync(ct);
        var tasks = all.Where(x => x.Status is not TaskStatus.Completed and not TaskStatus.Cancelled)
            .Where(x => x.DueAt is null || DateOnly.FromDateTime(x.DueAt.Value.LocalDateTime) <= date)
            .OrderByDescending(x => x.Priority).ThenBy(x => x.DueAt).ToArray();
        return new DayPlan(date, tasks, tasks.Sum(x => x.EstimateMinutes ?? 0), all.Count(x => x.Status == TaskStatus.Completed));
    }

    private async Task<List<DaylineTask>> ReadUnsafeAsync(CancellationToken ct)
    {
        if (!File.Exists(_filePath)) return [];
        await using var stream = File.OpenRead(_filePath);
        return await JsonSerializer.DeserializeAsync<List<DaylineTask>>(stream, JsonOptions, ct) ?? [];
    }

    private async Task WriteUnsafeAsync(List<DaylineTask> items, CancellationToken ct)
    {
        var temp = _filePath + ".tmp";
        await using (var stream = File.Create(temp))
            await JsonSerializer.SerializeAsync(stream, items, JsonOptions, ct);
        File.Move(temp, _filePath, true);
    }
}
