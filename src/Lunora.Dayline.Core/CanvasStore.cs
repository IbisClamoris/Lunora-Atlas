using System.Text.Json;

namespace Lunora.Dayline.Core;

public sealed class CanvasStore
{
    private readonly string _root;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public CanvasStore(string? root = null)
    {
        var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lunora", "Dayline");
        _root = root ?? Path.Combine(data, "Canvas");
        Directory.CreateDirectory(_root);
    }

    public async Task<IReadOnlyList<AtlasCanvasNode>> GetForProjectAsync(Guid projectId, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try { return await ReadAsync(projectId, ct); }
        finally { _gate.Release(); }
    }

    public async Task<AtlasCanvasNode> CreateAsync(CreateCanvasNodeRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Title)) throw new ArgumentException("Node title is required.");
        await _gate.WaitAsync(ct);
        try
        {
            var items = await ReadAsync(request.ProjectId, ct);
            var node = new AtlasCanvasNode(Guid.NewGuid(), request.ProjectId, request.Kind, request.Title.Trim(),
                request.Body, request.ReferenceId, Math.Max(0, request.X), Math.Max(0, request.Y), DateTimeOffset.Now);
            items.Add(node);
            await WriteAsync(request.ProjectId, items, ct);
            return node;
        }
        finally { _gate.Release(); }
    }

    public async Task<AtlasCanvasNode?> UpdateAsync(Guid projectId, Guid nodeId, UpdateCanvasNodeRequest request, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var items = await ReadAsync(projectId, ct);
            var index = items.FindIndex(x => x.Id == nodeId);
            if (index < 0) return null;
            var old = items[index];
            var updated = old with
            {
                Title = request.Title is null ? old.Title : request.Title.Trim(),
                Body = request.Body ?? old.Body,
                ReferenceId = request.ClearReference ? null : request.ReferenceId ?? old.ReferenceId,
                X = request.X is null ? old.X : Math.Max(0, request.X.Value),
                Y = request.Y is null ? old.Y : Math.Max(0, request.Y.Value),
                GroupId = request.SetGroup ? request.GroupId : old.GroupId,
                Color = request.SetColor ? request.Color : old.Color,
                IsCollapsed = request.IsCollapsed ?? old.IsCollapsed,
                IsLocked = request.IsLocked ?? old.IsLocked,
                TaskId = request.SetTask ? request.TaskId : old.TaskId,
                UpdatedAt = DateTimeOffset.Now
            };
            if (string.IsNullOrWhiteSpace(updated.Title)) throw new ArgumentException("Node title is required.");
            items[index] = updated;
            await WriteAsync(projectId, items, ct);
            return updated;
        }
        finally { _gate.Release(); }
    }

    public async Task<bool> DeleteAsync(Guid projectId, Guid nodeId, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var items = await ReadAsync(projectId, ct);
            if (items.RemoveAll(x => x.Id == nodeId) != 1) return false;
            await WriteAsync(projectId, items, ct);
            return true;
        }
        finally { _gate.Release(); }
    }

    public async Task ReplaceForProjectAsync(Guid projectId, IReadOnlyList<AtlasCanvasNode> nodes, CancellationToken ct = default)
    {
        if (nodes.Any(x => x.ProjectId != projectId) || nodes.Select(x => x.Id).Distinct().Count() != nodes.Count)
            throw new ArgumentException("Canvas snapshot is invalid.");
        await _gate.WaitAsync(ct);
        try { await WriteAsync(projectId, nodes.ToList(), ct); }
        finally { _gate.Release(); }
    }
    private string GetPath(Guid id) => Path.Combine(_root, id.ToString("N") + ".json");

    private async Task<List<AtlasCanvasNode>> ReadAsync(Guid id, CancellationToken ct)
    {
        var path = GetPath(id);
        if (!File.Exists(path)) return [];
        await using var stream = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync<List<AtlasCanvasNode>>(stream, Options, ct) ?? [];
    }

    private async Task WriteAsync(Guid id, List<AtlasCanvasNode> items, CancellationToken ct)
    {
        var path = GetPath(id);
        var temp = path + ".tmp";
        await using (var stream = File.Create(temp))
            await JsonSerializer.SerializeAsync(stream, items, Options, ct);
        File.Move(temp, path, true);
    }
}
