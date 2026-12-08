using System.Text.Json;

namespace Lunora.Dayline.Core;

public sealed class ProjectStore
{
    private readonly string _filePath;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public ProjectStore(string? filePath = null)
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lunora", "Dayline");
        Directory.CreateDirectory(root);
        _filePath = filePath ?? Path.Combine(root, "projects.json");
    }

    public async Task<IReadOnlyList<AtlasProject>> GetAllAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try { return await ReadAsync(ct); }
        finally { _gate.Release(); }
    }

    public async Task<AtlasProject> CreateAsync(CreateProjectRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Name)) throw new ArgumentException("Project name is required.");
        await _gate.WaitAsync(ct);
        try
        {
            var items = await ReadAsync(ct);
            var now = DateTimeOffset.Now;
            var project = new AtlasProject(Guid.NewGuid(), request.Name.Trim(), request.Description?.Trim(), "Active", now, now);
            items.Add(project);
            await WriteAsync(items, ct);
            return project;
        }
        finally { _gate.Release(); }
    }

    public async Task<AtlasProject?> UpdateAsync(Guid id, UpdateProjectRequest request, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var items = await ReadAsync(ct);
            var index = items.FindIndex(x => x.Id == id);
            if (index < 0) return null;
            var old = items[index];
            var updated = old with
            {
                Name = request.Name is null ? old.Name : request.Name.Trim(),
                Description = request.Description ?? old.Description,
                Status = request.Status ?? old.Status,
                UpdatedAt = DateTimeOffset.Now
            };
            if (string.IsNullOrWhiteSpace(updated.Name)) throw new ArgumentException("Project name is required.");
            items[index] = updated;
            await WriteAsync(items, ct);
            return updated;
        }
        finally { _gate.Release(); }
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var items = await ReadAsync(ct);
            if (items.RemoveAll(x => x.Id == id) != 1) return false;
            await WriteAsync(items, ct);
            return true;
        }
        finally { _gate.Release(); }
    }

    private async Task<List<AtlasProject>> ReadAsync(CancellationToken ct)
    {
        if (!File.Exists(_filePath)) return [];
        await using var stream = File.OpenRead(_filePath);
        return await JsonSerializer.DeserializeAsync<List<AtlasProject>>(stream, Options, ct) ?? [];
    }

    private async Task WriteAsync(List<AtlasProject> items, CancellationToken ct)
    {
        var temp = _filePath + ".tmp";
        await using (var stream = File.Create(temp))
            await JsonSerializer.SerializeAsync(stream, items, Options, ct);
        File.Move(temp, _filePath, true);
    }
}

public sealed class ProjectReferenceStore
{
    private readonly string _root;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public ProjectReferenceStore(string? root = null)
    {
        var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lunora", "Dayline");
        _root = root ?? Path.Combine(data, "References");
        Directory.CreateDirectory(_root);
    }

    public async Task<IReadOnlyList<ProjectReference>> GetForProjectAsync(Guid projectId, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try { return await ReadAsync(projectId, ct); }
        finally { _gate.Release(); }
    }

    public async Task<IReadOnlyList<ProjectReference>> GetAllAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var all = new List<ProjectReference>();
            foreach (var dir in Directory.EnumerateDirectories(_root))
            {
                if (!Guid.TryParse(Path.GetFileName(dir), out var id)) continue;
                all.AddRange(await ReadAsync(id, ct));
            }
            return all;
        }
        finally { _gate.Release(); }
    }

    public async Task<ProjectReference> AddAsync(AddProjectReferenceRequest request, CancellationToken ct = default)
    {
        if (!File.Exists(request.SourcePath)) throw new FileNotFoundException("Reference file not found.", request.SourcePath);
        await _gate.WaitAsync(ct);
        try
        {
            var folder = GetProjectFolder(request.ProjectId);
            Directory.CreateDirectory(folder);
            var originalName = Path.GetFileName(request.SourcePath);
            var extension = Path.GetExtension(originalName);
            var storedName = $"{Guid.NewGuid():N}{extension}";
            var destination = Path.Combine(folder, storedName);
            await using (var source = new FileStream(request.SourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true))
            await using (var target = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
                await source.CopyToAsync(target, ct);

            var info = new FileInfo(destination);
            var reference = new ProjectReference(Guid.NewGuid(), request.ProjectId, originalName, storedName,
                extension, info.Length, request.Category, request.Notes, request.TaskId, request.CanvasNodeId, DateTimeOffset.Now);
            var items = await ReadAsync(request.ProjectId, ct);
            items.Add(reference);
            await WriteAsync(request.ProjectId, items, ct);
            return reference;
        }
        finally { _gate.Release(); }
    }

    public string GetStoredPath(ProjectReference reference) =>
        Path.Combine(GetProjectFolder(reference.ProjectId), reference.StoredFileName);

    public async Task<bool> DeleteAsync(Guid projectId, Guid referenceId, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var items = await ReadAsync(projectId, ct);
            var item = items.FirstOrDefault(x => x.Id == referenceId);
            if (item is null) return false;
            items.Remove(item);
            var path = Path.Combine(GetProjectFolder(projectId), item.StoredFileName);
            if (File.Exists(path)) File.Delete(path);
            await WriteAsync(projectId, items, ct);
            return true;
        }
        finally { _gate.Release(); }
    }

    private string GetProjectFolder(Guid id) => Path.Combine(_root, id.ToString("N"));

    private async Task<List<ProjectReference>> ReadAsync(Guid projectId, CancellationToken ct)
    {
        var path = Path.Combine(GetProjectFolder(projectId), "references.json");
        if (!File.Exists(path)) return [];
        await using var stream = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync<List<ProjectReference>>(stream, Options, ct) ?? [];
    }

    private async Task WriteAsync(Guid projectId, List<ProjectReference> items, CancellationToken ct)
    {
        var folder = GetProjectFolder(projectId);
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "references.json");
        var temp = path + ".tmp";
        await using (var stream = File.Create(temp))
            await JsonSerializer.SerializeAsync(stream, items, Options, ct);
        File.Move(temp, path, true);
    }
}