using System.Text.Json;

namespace Lunora.Dayline.Core;

public sealed record TaskDependency(Guid Id, Guid ProjectTaskId, Guid PrerequisiteTaskId, DateTimeOffset CreatedAt);
public sealed record TaskDependencyRequest(Guid ProjectTaskId, IReadOnlyList<Guid> PrerequisiteTaskIds);

public sealed class TaskDependencyStore
{
    private readonly string _filePath;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public TaskDependencyStore(string? filePath = null)
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lunora", "Dayline");
        Directory.CreateDirectory(root);
        _filePath = filePath ?? Path.Combine(root, "task-dependencies.json");
    }

    public async Task<IReadOnlyList<TaskDependency>> GetAllAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try { return await ReadUnsafeAsync(ct); }
        finally { _gate.Release(); }
    }

    public async Task<IReadOnlyList<TaskDependency>> GetForTaskAsync(Guid taskId, CancellationToken ct = default)
    {
        var all = await GetAllAsync(ct);
        return all.Where(x => x.ProjectTaskId == taskId || x.PrerequisiteTaskId == taskId).ToArray();
    }

    public async Task SetPrerequisitesAsync(Guid taskId, IReadOnlyCollection<Guid> prerequisiteIds,
        IReadOnlyList<DaylineTask> tasks, CancellationToken ct = default)
    {
        if (prerequisiteIds.Contains(taskId)) throw new ArgumentException("Задача не может зависеть сама от себя.");
        var task = tasks.FirstOrDefault(x => x.Id == taskId) ?? throw new ArgumentException("Задача не найдена.");
        var unique = prerequisiteIds.Distinct().ToArray();
        foreach (var id in unique)
        {
            var prerequisite = tasks.FirstOrDefault(x => x.Id == id) ?? throw new ArgumentException("Одна из зависимых задач не найдена.");
            if (!string.Equals(task.Project, prerequisite.Project, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Зависимости можно создавать только между задачами одного проекта.");
        }

        await _gate.WaitAsync(ct);
        try
        {
            var items = await ReadUnsafeAsync(ct);
            var candidate = items.Where(x => x.ProjectTaskId != taskId).ToList();
            foreach (var id in unique)
                candidate.Add(new TaskDependency(Guid.NewGuid(), taskId, id, DateTimeOffset.Now));

            var graph = candidate.GroupBy(x => x.ProjectTaskId)
                .ToDictionary(g => g.Key, g => g.Select(x => x.PrerequisiteTaskId).ToArray());
            var visiting = new HashSet<Guid>();
            var visited = new HashSet<Guid>();
            bool HasCycle(Guid current)
            {
                if (visiting.Contains(current)) return true;
                if (visited.Contains(current)) return false;
                visiting.Add(current);
                if (graph.TryGetValue(current, out var next))
                    foreach (var child in next)
                        if (HasCycle(child)) return true;
                visiting.Remove(current);
                visited.Add(current);
                return false;
            }
            if (graph.Keys.Any(HasCycle)) throw new ArgumentException("Эта связь создаст циклическую зависимость.");

            await WriteUnsafeAsync(candidate, ct);
        }
        finally { _gate.Release(); }
    }

    public async Task<int> DeleteForTaskAsync(Guid taskId, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var items = await ReadUnsafeAsync(ct);
            var removed = items.RemoveAll(x => x.ProjectTaskId == taskId || x.PrerequisiteTaskId == taskId);
            if (removed > 0) await WriteUnsafeAsync(items, ct);
            return removed;
        }
        finally { _gate.Release(); }
    }

    private async Task<List<TaskDependency>> ReadUnsafeAsync(CancellationToken ct)
    {
        if (!File.Exists(_filePath)) return [];
        await using var stream = File.OpenRead(_filePath);
        return await JsonSerializer.DeserializeAsync<List<TaskDependency>>(stream, Options, ct) ?? [];
    }

    private async Task WriteUnsafeAsync(List<TaskDependency> items, CancellationToken ct)
    {
        var temp = _filePath + ".tmp";
        await using (var stream = File.Create(temp))
            await JsonSerializer.SerializeAsync(stream, items, Options, ct);
        File.Move(temp, _filePath, true);
    }
}
