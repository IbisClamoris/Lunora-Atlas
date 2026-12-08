using System.Text.Json;
namespace Lunora.Dayline.Core;

public sealed class CanvasSnapshotStore
{
    private readonly string _root;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    public CanvasSnapshotStore(string? root = null)
    {
        var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lunora", "Dayline");
        _root = root ?? Path.Combine(data, "CanvasSnapshots"); Directory.CreateDirectory(_root);
    }
    public async Task<IReadOnlyList<AtlasCanvasSnapshot>> GetForProjectAsync(Guid projectId, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct); try { var all = await ReadAsync(projectId, ct); return all.OrderByDescending(x => x.CreatedAt).ToList(); } finally { _gate.Release(); }
    }
    public async Task<AtlasCanvasSnapshot> CreateAsync(Guid projectId, string name, IReadOnlyList<AtlasCanvasNode> nodes, IReadOnlyList<AtlasCanvasConnection> connections, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Snapshot name is required.");
        if (nodes.Any(x => x.ProjectId != projectId) || connections.Any(x => x.ProjectId != projectId)) throw new ArgumentException("Snapshot project mismatch.");
        await _gate.WaitAsync(ct); try
        {
            var all = await ReadAsync(projectId, ct); var snapshot = new AtlasCanvasSnapshot(Guid.NewGuid(), projectId, name.Trim(), DateTimeOffset.Now, nodes.ToList(), connections.ToList());
            all.Add(snapshot); await WriteAsync(projectId, all, ct); return snapshot;
        } finally { _gate.Release(); }
    }
    public async Task<bool> DeleteAsync(Guid projectId, Guid snapshotId, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct); try { var all = await ReadAsync(projectId, ct); if (all.RemoveAll(x => x.Id == snapshotId) == 0) return false; await WriteAsync(projectId, all, ct); return true; } finally { _gate.Release(); }
    }
    private string GetPath(Guid id) => Path.Combine(_root, id.ToString("N") + ".json");
    private async Task<List<AtlasCanvasSnapshot>> ReadAsync(Guid id, CancellationToken ct)
    {
        var path = GetPath(id); if (!File.Exists(path)) return [];
        await using var stream = File.OpenRead(path); return await JsonSerializer.DeserializeAsync<List<AtlasCanvasSnapshot>>(stream, Options, ct) ?? [];
    }
    private async Task WriteAsync(Guid id, List<AtlasCanvasSnapshot> items, CancellationToken ct)
    {
        var path = GetPath(id); var temp = path + ".tmp"; await using (var stream = File.Create(temp)) await JsonSerializer.SerializeAsync(stream, items, Options, ct); File.Move(temp, path, true);
    }
}
