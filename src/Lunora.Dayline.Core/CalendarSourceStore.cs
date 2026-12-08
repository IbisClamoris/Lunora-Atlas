using System.Text.Json;

namespace Lunora.Dayline.Core;

public enum CalendarProviderKind { Local = 0, Google = 1, Windows = 3, LunoraAtelier = 4 }
public enum CalendarSyncDirection { ImportOnly, ExportOnly, Bidirectional }
public enum CalendarConnectionState { Local, NotConfigured, Disconnected, Connected, NeedsAttention }

public sealed record CalendarSource(
    Guid Id,
    CalendarProviderKind Provider,
    string Name,
    string? AccountLabel,
    bool IsEnabled,
    string Color,
    CalendarSyncDirection Direction,
    CalendarConnectionState State,
    DateTimeOffset? LastSyncedAt,
    string? LastError,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record CreateCalendarSourceRequest(
    CalendarProviderKind Provider,
    string? Name = null,
    string? AccountLabel = null,
    bool IsEnabled = true,
    string Color = "#4D8DB5",
    CalendarSyncDirection Direction = CalendarSyncDirection.ImportOnly);

public sealed record UpdateCalendarSourceRequest(
    string? Name = null,
    string? AccountLabel = null,
    bool? IsEnabled = null,
    string? Color = null,
    CalendarSyncDirection? Direction = null,
    CalendarConnectionState? State = null,
    DateTimeOffset? LastSyncedAt = null,
    string? LastError = null, bool ClearSyncMetadata = false);

public sealed class CalendarSourceStore
{
    private readonly string _path;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public CalendarSourceStore(string? path = null) =>
        _path = path ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lunora", "Dayline", "calendar-sources.json");

    private async Task<List<CalendarSource>> ReadAsync(CancellationToken ct)
    {
        if (!File.Exists(_path)) return [];
        await using var stream = File.OpenRead(_path);
        return await JsonSerializer.DeserializeAsync<List<CalendarSource>>(stream, cancellationToken: ct) ?? [];
    }

    private async Task WriteAsync(List<CalendarSource> items, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temp = _path + ".tmp";
        await using (var stream = File.Create(temp))
            await JsonSerializer.SerializeAsync(stream, items, Options, ct);
        File.Move(temp, _path, true);
    }

    public async Task<IReadOnlyList<CalendarSource>> GetAllAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try { return (await ReadAsync(ct)).OrderBy(x => x.Provider).ThenBy(x => x.Name).ToList(); }
        finally { _gate.Release(); }
    }

    public async Task<CalendarSource> EnsureLocalAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var items = await ReadAsync(ct);
            var local = items.FirstOrDefault(x => x.Provider == CalendarProviderKind.Local);
            if (local is not null) return local;
            var now = DateTimeOffset.Now;
            local = new CalendarSource(Guid.NewGuid(), CalendarProviderKind.Local, "Календарь Atlas", null, true, "#4D8DB5",
                CalendarSyncDirection.Bidirectional, CalendarConnectionState.Local, now, null, now, now);
            items.Add(local);
            await WriteAsync(items, ct);
            return local;
        }
        finally { _gate.Release(); }
    }

    public async Task<CalendarSource> CreateAsync(CreateCalendarSourceRequest request, CancellationToken ct = default)
    {
        if (request.Provider == CalendarProviderKind.Local) throw new ArgumentException("Локальный календарь Atlas создаётся автоматически.");
        await _gate.WaitAsync(ct);
        try
        {
            var items = await ReadAsync(ct);
            var existing = items.FirstOrDefault(x => x.Provider == request.Provider &&
                string.Equals(x.AccountLabel, request.AccountLabel, StringComparison.OrdinalIgnoreCase));
            if (existing is not null) return existing;
            var now = DateTimeOffset.Now;
            var name = string.IsNullOrWhiteSpace(request.Name) ? request.Provider switch
            {
                CalendarProviderKind.Google => "Google Calendar",
                CalendarProviderKind.Windows => "Календарь Windows",
                CalendarProviderKind.LunoraAtelier => "Lunora Atelier",
                _ => "Внешний календарь"
            } : request.Name.Trim();
            var state = request.Provider == CalendarProviderKind.Windows
                ? CalendarConnectionState.NeedsAttention
                : CalendarConnectionState.NotConfigured;
            var source = new CalendarSource(Guid.NewGuid(), request.Provider, name, request.AccountLabel?.Trim(),
                request.IsEnabled, request.Color, request.Direction, state, null, null, now, now);
            items.Add(source);
            await WriteAsync(items, ct);
            return source;
        }
        finally { _gate.Release(); }
    }

    public async Task<CalendarSource?> UpdateAsync(Guid id, UpdateCalendarSourceRequest request, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var items = await ReadAsync(ct);
            var index = items.FindIndex(x => x.Id == id);
            if (index < 0) return null;
            var old = items[index];
            if (old.Provider == CalendarProviderKind.Local && request.IsEnabled == false)
                throw new ArgumentException("Локальный календарь Atlas нельзя отключить.");
            var updated = old with
            {
                Name = string.IsNullOrWhiteSpace(request.Name) ? old.Name : request.Name.Trim(),
                AccountLabel = request.AccountLabel ?? old.AccountLabel,
                IsEnabled = request.IsEnabled ?? old.IsEnabled,
                Color = string.IsNullOrWhiteSpace(request.Color) ? old.Color : request.Color,
                Direction = request.Direction ?? old.Direction,
                State = request.State ?? old.State,
                LastSyncedAt = request.ClearSyncMetadata ? null : request.LastSyncedAt ?? old.LastSyncedAt,
                LastError = request.LastError,
                UpdatedAt = DateTimeOffset.Now
            };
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
            var item = items.FirstOrDefault(x => x.Id == id);
            if (item is null || item.Provider == CalendarProviderKind.Local) return false;
            items.Remove(item);
            await WriteAsync(items, ct);
            return true;
        }
        finally { _gate.Release(); }
    }
}
