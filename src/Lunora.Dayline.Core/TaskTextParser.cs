using System.Globalization;
using System.Text.RegularExpressions;

namespace Lunora.Dayline.Core;

public sealed record ParsedTaskDraft(
    string OriginalText,
    string Title,
    DateTimeOffset? DueAt,
    int? EstimateMinutes,
    TaskPriority Priority,
    string? Project,
    bool HasRecognizedDetails);

public sealed class TaskTextParser
{
    private static readonly Regex TimePattern = new(@"\b(?:в\s*)?([01]?\d|2[0-3]):([0-5]\d)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex DatePattern = new(@"\b(\d{1,2})[./](\d{1,2})(?:[./](\d{2,4}))?\b", RegexOptions.Compiled);
    private static readonly Regex DurationPattern = new(@"\b(?:(?:примерно|около|за)\s*)?(?:(\d+)\s*(?:ч|час(?:а|ов)?)\s*)?(\d+)\s*(?:мин(?:ут(?:у|ы)?)?|м)\b|\b(?:(?:примерно|около|за)\s*)?(\d+)\s*(?:ч|час(?:а|ов)?)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex ProjectPattern = new(@"\b(?:для проекта|проект)\s+([A-Za-zА-Яа-яЁё0-9._-]+)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public ParsedTaskDraft Parse(string input, DateTimeOffset? now = null)
    {
        var original = input.Trim();
        var working = original;
        var current = (now ?? DateTimeOffset.Now).ToLocalTime();
        var localDate = DateOnly.FromDateTime(current.DateTime);
        DateOnly? date = null;
        TimeOnly? time = null;
        int? estimate = null;
        var priority = TaskPriority.Normal;
        string? project = null;
        var recognized = false;

        if (Regex.IsMatch(working, @"\bпослезавтра\b", RegexOptions.IgnoreCase))
        {
            date = localDate.AddDays(2);
            working = Regex.Replace(working, @"\bпослезавтра\b", " ", RegexOptions.IgnoreCase);
            recognized = true;
        }
        else if (Regex.IsMatch(working, @"\bзавтра\b", RegexOptions.IgnoreCase))
        {
            date = localDate.AddDays(1);
            working = Regex.Replace(working, @"\bзавтра\b", " ", RegexOptions.IgnoreCase);
            recognized = true;
        }
        else if (Regex.IsMatch(working, @"\bсегодня\b", RegexOptions.IgnoreCase))
        {
            date = localDate;
            working = Regex.Replace(working, @"\bсегодня\b", " ", RegexOptions.IgnoreCase);
            recognized = true;
        }

        var dateMatch = DatePattern.Match(working);
        if (dateMatch.Success &&
            int.TryParse(dateMatch.Groups[1].Value, out var day) &&
            int.TryParse(dateMatch.Groups[2].Value, out var month))
        {
            var year = dateMatch.Groups[3].Success && int.TryParse(dateMatch.Groups[3].Value, out var parsedYear)
                ? (parsedYear < 100 ? 2000 + parsedYear : parsedYear)
                : current.Year;
            try
            {
                date = new DateOnly(year, month, day);
                working = working.Remove(dateMatch.Index, dateMatch.Length);
                recognized = true;
            }
            catch (ArgumentOutOfRangeException) { }
        }

        var timeMatch = TimePattern.Match(working);
        if (timeMatch.Success &&
            int.TryParse(timeMatch.Groups[1].Value, out var hour) &&
            int.TryParse(timeMatch.Groups[2].Value, out var minute))
        {
            time = new TimeOnly(hour, minute);
            working = working.Remove(timeMatch.Index, timeMatch.Length);
            recognized = true;
        }

        var simpleDuration = Regex.Match(working, @"\bполчаса\b", RegexOptions.IgnoreCase);
        if (simpleDuration.Success)
        {
            estimate = 30;
            working = working.Remove(simpleDuration.Index, simpleDuration.Length);
            recognized = true;
        }
        else
        {
            var wordHour = Regex.Match(working, @"(?<!\d\s)\b(?:примерно\s+|около\s+)?(?:один\s+)?час\b", RegexOptions.IgnoreCase);
            if (wordHour.Success)
            {
                estimate = 60;
                working = working.Remove(wordHour.Index, wordHour.Length);
                recognized = true;
            }
        }

        var durationMatch = DurationPattern.Match(working);
        if (estimate is null && durationMatch.Success)
        {
            var hours = durationMatch.Groups[1].Success ? int.Parse(durationMatch.Groups[1].Value, CultureInfo.InvariantCulture) :
                durationMatch.Groups[3].Success ? int.Parse(durationMatch.Groups[3].Value, CultureInfo.InvariantCulture) : 0;
            var minutes = durationMatch.Groups[2].Success ? int.Parse(durationMatch.Groups[2].Value, CultureInfo.InvariantCulture) : 0;
            var total = hours * 60 + minutes;
            if (total is >= 1 and <= 1440)
            {
                estimate = total;
                working = working.Remove(durationMatch.Index, durationMatch.Length);
                recognized = true;
            }
        }

        var projectMatch = ProjectPattern.Match(working);
        if (projectMatch.Success)
        {
            project = projectMatch.Groups[1].Value;
            working = working.Remove(projectMatch.Index, projectMatch.Length);
            recognized = true;
        }

        if (Regex.IsMatch(working, @"\b(срочно|немедленно|критично)\b", RegexOptions.IgnoreCase))
        {
            priority = TaskPriority.Urgent;
            working = Regex.Replace(working, @"\b(срочно|немедленно|критично)\b", " ", RegexOptions.IgnoreCase);
            recognized = true;
        }
        else if (Regex.IsMatch(working, @"\b(высокий приоритет|важно|важная|важную|важное)\b", RegexOptions.IgnoreCase))
        {
            priority = TaskPriority.High;
            working = Regex.Replace(working, @"\b(высокий приоритет|важно|важная|важную|важное)\b", " ", RegexOptions.IgnoreCase);
            recognized = true;
        }
        else if (Regex.IsMatch(working, @"\b(низкий приоритет|если будет время|не срочно)\b", RegexOptions.IgnoreCase))
        {
            priority = TaskPriority.Low;
            working = Regex.Replace(working, @"\b(низкий приоритет|если будет время|не срочно)\b", " ", RegexOptions.IgnoreCase);
            recognized = true;
        }
        else if (Regex.IsMatch(working, @"\b(обычный приоритет)\b", RegexOptions.IgnoreCase))
        {
            working = Regex.Replace(working, @"\bобычный приоритет\b", " ", RegexOptions.IgnoreCase);
            recognized = true;
        }

        var title = Regex.Replace(working, @"\s+", " ").Trim(' ', ',', '.', ';', ':', '-', '—');
        DateTimeOffset? dueAt = date is null && time is null
            ? null
            : new DateTimeOffset((date ?? localDate).ToDateTime(time ?? new TimeOnly(9, 0)), current.Offset);

        return new ParsedTaskDraft(original, title, dueAt, estimate, priority, project, recognized);
    }
}