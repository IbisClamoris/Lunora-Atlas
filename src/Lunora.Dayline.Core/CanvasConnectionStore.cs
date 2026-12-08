using System.Text.Json;

namespace Lunora.Dayline.Core;

public sealed class CanvasConnectionStore
{
    private readonly string _root;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public CanvasConnectionStore(string? root = null)
    {
        var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lunora", "Dayline");
        _root = root ?? Path.Combine(data, "CanvasConnections");
        Directory.CreateDirectory(_root);
    }

    public async Task<IReadOnlyList<AtlasCanvasConnection>> GetForProjectAsync(Guid projectId, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try { return await ReadAsync(projectId, ct); }
        finally { _gate.Release(); }
    }

    public async Task<AtlasCanvasConnection> CreateAsync(CreateCanvasConnectionRequest request, CancellationToken ct = default)
    {
        if (request.FromNodeId == request.ToNodeId) throw new ArgumentException("A connection must link two different blocks.");
        await _gate.WaitAsync(ct);
        try
        {
            var path = GetPath(request.ProjectId);
            var nodesPath = Path.Combine(Path.GetDirectoryName(path)!, "unused");
            var items = await ReadAsync(request.ProjectId, ct);
            if (items.Any(x => x.FromNodeId == request.FromNodeId && x.ToNodeId == request.ToNodeId))
                throw new ArgumentException("This connection already exists.");
            var connection = new AtlasCanvasConnection(Guid.NewGuid(), request.ProjectId,
                request.FromNodeId, request.ToNodeId, request.Label?.Trim() ?? "", DateTimeOffset.Now);
            items.Add(connection);
            await WriteAsync(request.ProjectId, items, ct);
            return connection;
        }
        finally { _gate.Release(); }
    }

    public async Task<AtlasCanvasConnection?> UpdateLabelAsync(Guid projectId, Guid connectionId, string label, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var items = await ReadAsync(projectId, ct);
            var index = items.FindIndex(x => x.Id == connectionId);
            if (index < 0) return null;
            var updated = items[index] with { Label = label.Trim(), UpdatedAt = DateTimeOffset.Now };
            items[index] = updated;
            await WriteAsync(projectId, items, ct);
            return updated;
        }
        finally { _gate.Release(); }
    }
    public async Task<bool> DeleteAsync(Guid projectId, Guid connectionId, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var items = await ReadAsync(projectId, ct);
            if (items.RemoveAll(x => x.Id == connectionId) != 1) return false;
            await WriteAsync(projectId, items, ct);
            return true;
        }
        finally { _gate.Release(); }
    }

    public async Task<int> DeleteForNodeAsync(Guid projectId, Guid nodeId, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var items = await ReadAsync(projectId, ct);
            var removed = items.RemoveAll(x => x.FromNodeId == nodeId || x.ToNodeId == nodeId);
            if (removed > 0) await WriteAsync(projectId, items, ct);
            return removed;
        }
        finally { _gate.Release(); }
    }

    public async Task ReplaceForProjectAsync(Guid projectId, IReadOnlyList<AtlasCanvasConnection> connections, CancellationToken ct = default)
    {
        if (connections.Any(x => x.ProjectId != projectId) || connections.Select(x => x.Id).Distinct().Count() != connections.Count)
            throw new ArgumentException("Canvas connection snapshot is invalid.");
        await _gate.WaitAsync(ct);
        try { await WriteAsync(projectId, connections.ToList(), ct); }
        finally { _gate.Release(); }
    }
    private string GetPath(Guid id) => Path.Combine(_root, id.ToString("N") + ".json");
    private async Task<List<AtlasCanvasConnection>> ReadAsync(Guid id, CancellationToken ct)
    {
        var path = GetPath(id);
        if (!File.Exists(path)) return [];
        await using var stream = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync<List<AtlasCanvasConnection>>(stream, Options, ct) ?? [];
    }
    private async Task WriteAsync(Guid id, List<AtlasCanvasConnection> items, CancellationToken ct)
    {
        var path = GetPath(id);
        var temp = path + ".tmp";
        await using (var stream = File.Create(temp))
            await JsonSerializer.SerializeAsync(stream, items, Options, ct);
        File.Move(temp, path, true);
    }
}
