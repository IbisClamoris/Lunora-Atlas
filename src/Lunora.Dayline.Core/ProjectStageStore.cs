using System.Text.Json;

namespace Lunora.Dayline.Core;

public sealed record ProjectStage(
    Guid Id, Guid ProjectId, string Name, string? Description,
    DateOnly? StartsOn, DateOnly? EndsOn, string Status, int SortOrder,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

public sealed record CreateProjectStageRequest(
    Guid ProjectId, string Name, string? Description = null,
    DateOnly? StartsOn = null, DateOnly? EndsOn = null, string Status = "Planned");

public sealed record UpdateProjectStageRequest(
    string? Name = null, string? Description = null,
    DateOnly? StartsOn = null, DateOnly? EndsOn = null,
    string? Status = null, int? SortOrder = null,
    bool ClearStartsOn = false, bool ClearEndsOn = false);

public sealed class ProjectStageStore
{
    private readonly string _root;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public ProjectStageStore(string? root = null)
    {
        var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lunora", "Dayline");
        _root = root ?? Path.Combine(data, "ProjectStages");
        Directory.CreateDirectory(_root);
    }

    public async Task<IReadOnlyList<ProjectStage>> GetForProjectAsync(Guid projectId, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try { return await ReadAsync(projectId, ct); }
        finally { _gate.Release(); }
    }

    public async Task<ProjectStage> CreateAsync(CreateProjectStageRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Name)) throw new ArgumentException("Stage name is required.");
        if (request.StartsOn is not null && request.EndsOn is not null && request.EndsOn < request.StartsOn)
            throw new ArgumentException("Stage end date cannot be before its start date.");
        await _gate.WaitAsync(ct);
        try
        {
            var items = await ReadAsync(request.ProjectId, ct);
            var now = DateTimeOffset.Now;
            var stage = new ProjectStage(Guid.NewGuid(), request.ProjectId, request.Name.Trim(),
                request.Description?.Trim(), request.StartsOn, request.EndsOn,
                NormalizeStatus(request.Status), items.Count, now, now);
            items.Add(stage);
            await WriteAsync(request.ProjectId, items, ct);
            return stage;
        }
        finally { _gate.Release(); }
    }

    public async Task<ProjectStage?> UpdateAsync(Guid projectId, Guid id, UpdateProjectStageRequest request, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var items = await ReadAsync(projectId, ct);
            var index = items.FindIndex(x => x.Id == id);
            if (index < 0) return null;
            var old = items[index];
            var updated = old with
            {
                Name = request.Name is null ? old.Name : request.Name.Trim(),
                Description = request.Description ?? old.Description,
                StartsOn = request.ClearStartsOn ? null : request.StartsOn ?? old.StartsOn,
                EndsOn = request.ClearEndsOn ? null : request.EndsOn ?? old.EndsOn,
                Status = request.Status is null ? old.Status : NormalizeStatus(request.Status),
                SortOrder = request.SortOrder ?? old.SortOrder,
                UpdatedAt = DateTimeOffset.Now
            };
            if (string.IsNullOrWhiteSpace(updated.Name)) throw new ArgumentException("Stage name is required.");
            if (updated.StartsOn is not null && updated.EndsOn is not null && updated.EndsOn < updated.StartsOn)
                throw new ArgumentException("Stage end date cannot be before its start date.");
            items[index] = updated;
            await WriteAsync(projectId, items, ct);
            return updated;
        }
        finally { _gate.Release(); }
    }

    public async Task<bool> DeleteAsync(Guid projectId, Guid id, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var items = await ReadAsync(projectId, ct);
            if (items.RemoveAll(x => x.Id == id) != 1) return false;
            for (var i = 0; i < items.Count; i++) items[i] = items[i] with { SortOrder = i };
            await WriteAsync(projectId, items, ct);
            return true;
        }
        finally { _gate.Release(); }
    }

    public async Task DeleteForProjectAsync(Guid projectId, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var path = GetPath(projectId);
            if (File.Exists(path)) File.Delete(path);
        }
        finally { _gate.Release(); }
    }

    private static string NormalizeStatus(string? value) => value switch
    {
        "Active" => "Active",
        "Completed" => "Completed",
        "OnHold" => "OnHold",
        _ => "Planned"
    };

    private string GetPath(Guid projectId) => Path.Combine(_root, projectId.ToString("N") + ".json");

    private async Task<List<ProjectStage>> ReadAsync(Guid projectId, CancellationToken ct)
    {
        var path = GetPath(projectId);
        if (!File.Exists(path)) return [];
        await using var stream = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync<List<ProjectStage>>(stream, Options, ct) ?? [];
    }

    private async Task WriteAsync(Guid projectId, List<ProjectStage> items, CancellationToken ct)
    {
        Directory.CreateDirectory(_root);
        var path = GetPath(projectId);
        var temp = path + ".tmp";
        await using (var stream = File.Create(temp))
            await JsonSerializer.SerializeAsync(stream, items, Options, ct);
        File.Move(temp, path, true);
    }
}
