using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Lunora.Dayline.Core;

public sealed record OutlookCalendarImportResult(int ImportedOrUpdated, int Skipped);

public static class OutlookCalendarSync
{
    private static readonly HttpClient Http = new();

    public static async Task<OutlookCalendarImportResult> ImportAsync(
        CalendarBlockStore store, string clientId, CancellationToken ct = default)
    {
        var token = await CalendarOAuthClient.GetValidAccessTokenAsync("Outlook", clientId, null, ct);
        var from = DateTimeOffset.UtcNow.AddDays(-30);
        var to = DateTimeOffset.UtcNow.AddDays(365);
        var url = "https://graph.microsoft.com/v1.0/me/calendarView"
            + "?startDateTime=" + Uri.EscapeDataString(from.ToString("O", CultureInfo.InvariantCulture))
            + "&endDateTime=" + Uri.EscapeDataString(to.ToString("O", CultureInfo.InvariantCulture))
            + "&$top=500"
            + "&$select=id,subject,bodyPreview,start,end,isAllDay,showAs,isCancelled,location,type";
        var changed = 0;
        var skipped = 0;

        while (!string.IsNullOrWhiteSpace(url))
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Headers.TryAddWithoutValidation("Prefer", "outlook.timezone=\"UTC\"");
            using var response = await Http.SendAsync(request, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
            {
                var detail = "HTTP " + (int)response.StatusCode;
                try
                {
                    using var error = JsonDocument.Parse(body);
                    if (error.RootElement.TryGetProperty("error", out var e) &&
                        e.TryGetProperty("message", out var message))
                        detail += ": " + message.GetString();
                }
                catch { }
                throw new InvalidOperationException("Microsoft Graph не смог прочитать календарь (" + detail + "). Проверь разрешение Calendars.ReadWrite.");
            }

            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.TryGetProperty("value", out var events) && events.ValueKind == JsonValueKind.Array)
            {
                foreach (var ev in events.EnumerateArray())
                {
                    if (ev.TryGetProperty("isCancelled", out var cancelled) && cancelled.ValueKind == JsonValueKind.True)
                    {
                        skipped++;
                        continue;
                    }
                    if (!ev.TryGetProperty("id", out var idNode) || string.IsNullOrWhiteSpace(idNode.GetString()) ||
                        !ev.TryGetProperty("start", out var startNode) || !ev.TryGetProperty("end", out var endNode))
                    {
                        skipped++;
                        continue;
                    }
                    var start = ReadUtc(startNode);
                    var end = ReadUtc(endNode);
                    if (start is null || end is null || end <= start)
                    {
                        skipped++;
                        continue;
                    }
                    var title = ev.TryGetProperty("subject", out var subject) ? subject.GetString() : null;
                    var notes = ev.TryGetProperty("bodyPreview", out var preview) ? preview.GetString() : null;
                    if (ev.TryGetProperty("location", out var location) &&
                        location.TryGetProperty("displayName", out var displayName) &&
                        !string.IsNullOrWhiteSpace(displayName.GetString()))
                        notes = string.IsNullOrWhiteSpace(notes)
                            ? "Место: " + displayName.GetString()
                            : notes + Environment.NewLine + "Место: " + displayName.GetString();

                    var allDay = ev.TryGetProperty("isAllDay", out var allDayNode) &&
                        allDayNode.ValueKind == JsonValueKind.True;
                    await store.UpsertExternalAsync("Outlook", idNode.GetString()!,
                        new CreateCalendarBlockRequest(
                            string.IsNullOrWhiteSpace(title) ? "(Без названия)" : title!,
                            start.Value, end.Value, "Outlook", notes, allDay), ct);
                    changed++;
                }
            }

            url = root.TryGetProperty("@odata.nextLink", out var next) ? next.GetString() : null;
        }

        return new OutlookCalendarImportResult(changed, skipped);
    }

    private static DateTimeOffset? ReadUtc(JsonElement node)
    {
        if (!node.TryGetProperty("dateTime", out var value) ||
            !DateTime.TryParse(value.GetString(), CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var date))
            return null;
        return new DateTimeOffset(DateTime.SpecifyKind(date, DateTimeKind.Utc));
    }
}
