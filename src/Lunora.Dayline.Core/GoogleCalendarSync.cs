using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Lunora.Dayline.Core;

public sealed record GoogleCalendarImportResult(int ImportedOrUpdated, int Skipped);
public sealed record GoogleCalendarSyncResult(int ImportedOrUpdated, int Exported, int Skipped);

public static class GoogleCalendarSync
{
    private static readonly HttpClient Http = new();
    private const string BaseUrl = "https://www.googleapis.com/calendar/v3/calendars/primary/events";

    public static async Task<GoogleCalendarSyncResult> SyncAsync(
        CalendarBlockStore store, string clientId, string? clientSecret = null, CancellationToken ct = default)
    {
        var imported = await ImportAsync(store, clientId, clientSecret, ct);
        var exported = await ExportAtlasEventsAsync(store, clientId, clientSecret, ct);
        return new GoogleCalendarSyncResult(imported.ImportedOrUpdated, exported, imported.Skipped);
    }

    public static async Task<GoogleCalendarImportResult> ImportAsync(
        CalendarBlockStore store, string clientId, string? clientSecret = null, CancellationToken ct = default, string? accessToken = null, HttpClient? httpClient = null)
    {
        var token = accessToken ?? await CalendarOAuthClient.GetValidAccessTokenAsync("Google", clientId, clientSecret, ct);
        var http = httpClient ?? Http;
        var from = DateTimeOffset.UtcNow.AddDays(-30);
        var to = DateTimeOffset.UtcNow.AddDays(365);
        string? pageToken = null;
        var changed = 0;
        var skipped = 0;

        do
        {
            var url = BaseUrl + "?singleEvents=true&showDeleted=true&orderBy=startTime&maxResults=2500"
                + "&timeMin=" + Uri.EscapeDataString(from.ToString("O", CultureInfo.InvariantCulture))
                + "&timeMax=" + Uri.EscapeDataString(to.ToString("O", CultureInfo.InvariantCulture));
            if (!string.IsNullOrWhiteSpace(pageToken)) url += "&pageToken=" + Uri.EscapeDataString(pageToken);
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await http.SendAsync(request, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException("Google Calendar API вернул HTTP " + (int)response.StatusCode + ". Проверь доступ к календарю и включение Calendar API.");
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
            {
                foreach (var ev in items.EnumerateArray())
                {
                    if (!ev.TryGetProperty("id", out var idNode) || string.IsNullOrWhiteSpace(idNode.GetString())) { skipped++; continue; }
                    var id = idNode.GetString()!;
                    if (ev.TryGetProperty("status", out var status) && status.GetString() == "cancelled")
                    {
                        await store.DeleteExternalAsync("Google", id, ct);
                        continue;
                    }
                    var title = ev.TryGetProperty("summary", out var summary) ? summary.GetString() : null;
                    if (!ev.TryGetProperty("start", out var startNode) || !ev.TryGetProperty("end", out var endNode)) { skipped++; continue; }
                    var start = ReadDate(startNode);
                    var end = ReadDate(endNode);
                    if (start is null || end is null || end <= start) { skipped++; continue; }
                    var allDay = startNode.TryGetProperty("date", out _);
                    var notes = ev.TryGetProperty("description", out var desc) ? desc.GetString() : null;
                    var location = ev.TryGetProperty("location", out var loc) ? loc.GetString() : null;
                    if (!string.IsNullOrWhiteSpace(location))
                        notes = string.IsNullOrWhiteSpace(notes) ? "Место: " + location : notes + Environment.NewLine + "Место: " + location;
                    await store.UpsertExternalAsync("Google", id,
                        new CreateCalendarBlockRequest(string.IsNullOrWhiteSpace(title) ? "(Без названия)" : title!, start.Value, end.Value, "Google Calendar", notes, allDay), ct);
                    changed++;
                }
            }
            pageToken = root.TryGetProperty("nextPageToken", out var next) ? next.GetString() : null;
        } while (!string.IsNullOrWhiteSpace(pageToken));

        return new GoogleCalendarImportResult(changed, skipped);
    }

    public static async Task<int> ExportAtlasEventsAsync(
        CalendarBlockStore store, string clientId, string? clientSecret = null, CancellationToken ct = default, string? accessToken = null, HttpClient? httpClient = null)
    {
        var token = accessToken ?? await CalendarOAuthClient.GetValidAccessTokenAsync("Google", clientId, clientSecret, ct);
        var http = httpClient ?? Http;
        var all = await store.GetAllAsync(ct);
        var exported = 0;
        foreach (var item in all.Where(x => x.OriginProvider == "Atlas" && (x.ExternalProvider != "Google" || string.IsNullOrWhiteSpace(x.ExternalId))))
        {
            var payload = new Dictionary<string, object?>
            {
                ["summary"] = item.Title,
                ["description"] = item.Notes,
                ["start"] = item.IsAllDay
                    ? new Dictionary<string, string> { ["date"] = item.StartsAt.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) }
                    : new Dictionary<string, string> { ["dateTime"] = item.StartsAt.ToString("o", CultureInfo.InvariantCulture) },
                ["end"] = item.IsAllDay
                    ? new Dictionary<string, string> { ["date"] = item.EndsAt.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) }
                    : new Dictionary<string, string> { ["dateTime"] = item.EndsAt.ToString("o", CultureInfo.InvariantCulture) }
            };
            using var request = new HttpRequestMessage(HttpMethod.Post, BaseUrl);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
            using var response = await http.SendAsync(request, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException("Не удалось экспортировать событие в Google Calendar: HTTP " + (int)response.StatusCode);
            using var doc = JsonDocument.Parse(body);
            var externalId = doc.RootElement.GetProperty("id").GetString();
            if (string.IsNullOrWhiteSpace(externalId)) continue;
            await store.AttachExternalAsync(item.Id, "Google", externalId, ct);
            exported++;
        }
        return exported;
    }


    public static async Task UpdateRemoteAsync(
        CalendarBlock item, string clientId, string? clientSecret = null, CancellationToken ct = default)
    {
        if (item.ExternalProvider != "Google" || string.IsNullOrWhiteSpace(item.ExternalId)) return;
        var token = await CalendarOAuthClient.GetValidAccessTokenAsync("Google", clientId, clientSecret, ct);
        var payload = new Dictionary<string, object?>
        {
            ["summary"] = item.Title,
            ["description"] = item.Notes,
            ["start"] = item.IsAllDay
                ? new Dictionary<string, string> { ["date"] = item.StartsAt.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) }
                : new Dictionary<string, string> { ["dateTime"] = item.StartsAt.ToString("o", CultureInfo.InvariantCulture) },
            ["end"] = item.IsAllDay
                ? new Dictionary<string, string> { ["date"] = item.EndsAt.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) }
                : new Dictionary<string, string> { ["dateTime"] = item.EndsAt.ToString("o", CultureInfo.InvariantCulture) }
        };
        using var request = new HttpRequestMessage(HttpMethod.Patch, BaseUrl + "/" + Uri.EscapeDataString(item.ExternalId));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        using var response = await Http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException("Не удалось обновить событие в Google Calendar: HTTP " + (int)response.StatusCode);
    }
    public static async Task DeleteRemoteAsync(
        CalendarBlock item, string clientId, string? clientSecret = null, CancellationToken ct = default)
    {
        if (item.ExternalProvider != "Google" || string.IsNullOrWhiteSpace(item.ExternalId)) return;
        var token = await CalendarOAuthClient.GetValidAccessTokenAsync("Google", clientId, clientSecret, ct);
        using var request = new HttpRequestMessage(HttpMethod.Delete, BaseUrl + "/" + Uri.EscapeDataString(item.ExternalId));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await Http.SendAsync(request, ct);
        if (response.StatusCode != HttpStatusCode.NoContent && response.StatusCode != HttpStatusCode.NotFound && response.StatusCode != HttpStatusCode.Gone)
            throw new InvalidOperationException("Не удалось удалить событие в Google Calendar: HTTP " + (int)response.StatusCode);
    }

    private static DateTimeOffset? ReadDate(JsonElement node)
    {
        if (node.TryGetProperty("dateTime", out var dateTime) &&
            DateTimeOffset.TryParse(dateTime.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var value))
            return value;
        if (node.TryGetProperty("date", out var date) &&
            DateOnly.TryParse(date.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            return new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), TimeZoneInfo.Local.GetUtcOffset(day.ToDateTime(TimeOnly.MinValue)));
        return null;
    }
}
