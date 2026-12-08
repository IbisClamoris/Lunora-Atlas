namespace Lunora.Dayline.Core;
public sealed record CalendarBlock(Guid Id, string Title, DateTimeOffset StartsAt, DateTimeOffset EndsAt, string Category, string? Notes, bool IsAllDay, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, string? ExternalProvider = null, string? ExternalId = null, string? OriginProvider = null);
public sealed record CreateCalendarBlockRequest(string Title, DateTimeOffset StartsAt, DateTimeOffset EndsAt, string Category = "Личное", string? Notes = null, bool IsAllDay = false);
public sealed record UpdateCalendarBlockRequest(string? Title = null, DateTimeOffset? StartsAt = null, DateTimeOffset? EndsAt = null, string? Category = null, string? Notes = null, bool? IsAllDay = null);
public sealed class CalendarBlockStore
{
    private readonly string _path;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private static readonly System.Text.Json.JsonSerializerOptions Options = new() { WriteIndented = true };
    public CalendarBlockStore(string? path = null) => _path = path ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lunora", "Dayline", "calendar-blocks.json");
    private async Task<List<CalendarBlock>> ReadAsync(CancellationToken ct) { if (!File.Exists(_path)) return []; await using var s=File.OpenRead(_path); return await System.Text.Json.JsonSerializer.DeserializeAsync<List<CalendarBlock>>(s,cancellationToken:ct) ?? []; }
    private async Task WriteAsync(List<CalendarBlock> items,CancellationToken ct) { Directory.CreateDirectory(Path.GetDirectoryName(_path)!); var tmp=_path+".tmp"; await using(var s=File.Create(tmp)) await System.Text.Json.JsonSerializer.SerializeAsync(s,items,Options,ct); File.Move(tmp,_path,true); }
    public async Task<IReadOnlyList<CalendarBlock>> GetRangeAsync(DateTimeOffset from,DateTimeOffset to,CancellationToken ct=default) { await _gate.WaitAsync(ct); try{return (await ReadAsync(ct)).Where(x=>x.StartsAt<to&&x.EndsAt>from).OrderBy(x=>x.StartsAt).ToList();}finally{_gate.Release();} }
    public async Task<IReadOnlyList<CalendarBlock>> GetAllAsync(CancellationToken ct=default) { await _gate.WaitAsync(ct); try{return (await ReadAsync(ct)).OrderBy(x=>x.StartsAt).ToList();}finally{_gate.Release();} }
    public async Task<CalendarBlock> CreateAsync(CreateCalendarBlockRequest r,CancellationToken ct=default) { var title=r.Title?.Trim(); if(string.IsNullOrWhiteSpace(title))throw new ArgumentException("У события должно быть название."); if(r.EndsAt<=r.StartsAt)throw new ArgumentException("Окончание события должно быть позже начала."); var now=DateTimeOffset.Now; var item=new CalendarBlock(Guid.NewGuid(),title,r.StartsAt,r.EndsAt,string.IsNullOrWhiteSpace(r.Category)?"Личное":r.Category.Trim(),r.Notes?.Trim(),r.IsAllDay,now,now, null, null, "Atlas"); await _gate.WaitAsync(ct);try{var a=await ReadAsync(ct);a.Add(item);await WriteAsync(a,ct);return item;}finally{_gate.Release();} }
    public async Task<CalendarBlock?> UpdateAsync(Guid id,UpdateCalendarBlockRequest r,CancellationToken ct=default) { await _gate.WaitAsync(ct);try{var a=await ReadAsync(ct);var i=a.FindIndex(x=>x.Id==id);if(i<0)return null;var old=a[i];var start=r.StartsAt??old.StartsAt;var end=r.EndsAt??old.EndsAt;if(end<=start)throw new ArgumentException("Окончание события должно быть позже начала.");var item=old with{Title=string.IsNullOrWhiteSpace(r.Title)?old.Title:r.Title.Trim(),StartsAt=start,EndsAt=end,Category=r.Category?.Trim()??old.Category,Notes=r.Notes??old.Notes,IsAllDay=r.IsAllDay??old.IsAllDay,UpdatedAt=DateTimeOffset.Now};a[i]=item;await WriteAsync(a,ct);return item;}finally{_gate.Release();} }
    public async Task<CalendarBlock> UpsertExternalAsync(string provider, string externalId, CreateCalendarBlockRequest request, CancellationToken ct=default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var items = await ReadAsync(ct);
            var index = items.FindIndex(x => x.ExternalProvider == provider && x.ExternalId == externalId);
            var now = DateTimeOffset.Now;
            CalendarBlock item;
            if (index >= 0)
            {
                var old = items[index];
                item = old with { Title = request.Title.Trim(), StartsAt = request.StartsAt, EndsAt = request.EndsAt, Category = request.Category, Notes = request.Notes, IsAllDay = request.IsAllDay, UpdatedAt = now };
                items[index] = item;
            }
            else
            {
                item = new CalendarBlock(Guid.NewGuid(), request.Title.Trim(), request.StartsAt, request.EndsAt, request.Category, request.Notes, request.IsAllDay, now, now, provider, externalId, provider);
                items.Add(item);
            }
            await WriteAsync(items, ct);
            return item;
        }
        finally { _gate.Release(); }
    }    public async Task<CalendarBlock?> GetByIdAsync(Guid id, CancellationToken ct=default)
    {
        await _gate.WaitAsync(ct);
        try { return (await ReadAsync(ct)).FirstOrDefault(x => x.Id == id); }
        finally { _gate.Release(); }
    }

    public async Task<CalendarBlock?> AttachExternalAsync(Guid id, string provider, string externalId, CancellationToken ct=default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var items = await ReadAsync(ct);
            var index = items.FindIndex(x => x.Id == id);
            if (index < 0) return null;
            var item = items[index] with { ExternalProvider = provider, ExternalId = externalId, UpdatedAt = DateTimeOffset.Now };
            items[index] = item;
            await WriteAsync(items, ct);
            return item;
        }
        finally { _gate.Release(); }
    }
    public async Task<bool> DeleteExternalAsync(string provider, string externalId, CancellationToken ct=default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var items = await ReadAsync(ct);
            var removed = items.RemoveAll(x => x.ExternalProvider == provider && x.ExternalId == externalId) > 0;
            if (removed) await WriteAsync(items, ct);
            return removed;
        }
        finally { _gate.Release(); }
    }
    public async Task<bool> DeleteAsync(Guid id,CancellationToken ct=default) { await _gate.WaitAsync(ct);try{var a=await ReadAsync(ct);var ok=a.RemoveAll(x=>x.Id==id)>0;if(ok)await WriteAsync(a,ct);return ok;}finally{_gate.Release();} }
}
