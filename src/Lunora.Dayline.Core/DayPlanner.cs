namespace Lunora.Dayline.Core;

public sealed record DayPlanBlock(
    Guid TaskId, string Title, DateTimeOffset StartsAt, DateTimeOffset EndsAt,
    int DurationMinutes, bool IsEstimated, bool IsOverdue, string PriorityLabel,
    bool IsBreak = false);

public sealed record DaySchedule(
    DateOnly Date, IReadOnlyList<DayPlanBlock> Blocks, IReadOnlyList<DaylineTask> Unscheduled,
    int TotalMinutes, int AvailableMinutes, int EstimatedTaskCount);

public sealed class DayPlanner
{
    private const int DefaultEstimateMinutes = 30;


    public DaySchedule Build(IEnumerable<DaylineTask> source, DateOnly date, DateTimeOffset? now = null, IReadOnlyList<Guid>? preferredOrder = null, TimeOnly? workdayStart = null, TimeOnly? workdayEnd = null, int focusIntervalMinutes = 90, int breakMinutes = 10, IReadOnlyList<CalendarBlock>? busyBlocks = null)
    {
        var current = (now ?? DateTimeOffset.Now).ToLocalTime();
        var localNow = current.DateTime;
        var isToday = date == DateOnly.FromDateTime(localNow);
        var configuredStart = date.ToDateTime(workdayStart ?? new TimeOnly(9, 0));
        var configuredEnd = date.ToDateTime(workdayEnd ?? new TimeOnly(18, 0));
        var start = isToday ? (localNow > configuredStart ? localNow : configuredStart) : configuredStart;
        var end = configuredEnd;
        var available = start >= end ? 0 : Math.Max(0, (int)(end - start).TotalMinutes);

        var candidates = source
            .Where(x => x.Status is not TaskStatus.Completed and not TaskStatus.Cancelled)
            .Where(x => x.DueAt is null || DateOnly.FromDateTime(x.DueAt.Value.LocalDateTime) <= date)
            .OrderBy(x => preferredOrder is not null && preferredOrder.Contains(x.Id) ? Array.IndexOf(preferredOrder.ToArray(), x.Id) : int.MaxValue)
            .ThenBy(x => x.DueAt is not null && x.DueAt.Value < current ? 0 : 1)
            .ThenBy(x => x.DueAt ?? DateTimeOffset.MaxValue)
            .ThenByDescending(x => x.Priority)
            .ThenBy(x => x.CreatedAt)
            .ToList();

        var blocks = new List<DayPlanBlock>();
        var unscheduled = new List<DaylineTask>();
        var cursor = start;
        var used = 0;
        var estimatedCount = 0;
        var focusMinutes = 0;

        foreach (var task in candidates)
        {
            var isEstimated = task.EstimateMinutes is null;
            var duration = task.EstimateMinutes ?? DefaultEstimateMinutes;
            if (isEstimated) estimatedCount++;

            var breakBeforeTask = focusMinutes >= focusIntervalMinutes;
            var proposedStart = cursor.AddMinutes(breakBeforeTask ? breakMinutes : 0);
            while (true)
            {
                var conflict = (busyBlocks ?? []).Where(x => !x.IsAllDay && x.StartsAt.LocalDateTime < proposedStart.AddMinutes(duration) && x.EndsAt.LocalDateTime > proposedStart).OrderBy(x => x.EndsAt).FirstOrDefault();
                if (conflict is null) break;
                cursor = conflict.EndsAt.LocalDateTime > cursor ? conflict.EndsAt.LocalDateTime : cursor;
                proposedStart = cursor.AddMinutes(breakBeforeTask ? breakMinutes : 0);
            }
            var proposedEnd = proposedStart.AddMinutes(duration);
            var hasFutureDeadline = task.DueAt is not null && task.DueAt.Value > current;
            var missesDeadline = hasFutureDeadline && proposedEnd > task.DueAt!.Value.LocalDateTime;

            if (used + duration + (breakBeforeTask ? breakMinutes : 0) > available || proposedEnd > end || missesDeadline)
            {
                unscheduled.Add(task);
                continue;
            }

            if (breakBeforeTask)
            {
                var breakStart = new DateTimeOffset(cursor, current.Offset);
                var breakEnd = new DateTimeOffset(cursor.AddMinutes(breakMinutes), current.Offset);
                blocks.Add(new DayPlanBlock(Guid.Empty, "Перерыв · немного передохнуть", breakStart, breakEnd,
                    breakMinutes, false, false, "Пауза", true));
                cursor = breakEnd.DateTime;
                focusMinutes = 0;
            }

            var startAt = new DateTimeOffset(cursor, current.Offset);
            var endAt = new DateTimeOffset(cursor.AddMinutes(duration), current.Offset);
            var overdue = task.DueAt is not null && task.DueAt.Value < current;
            blocks.Add(new DayPlanBlock(task.Id, task.Title, startAt, endAt, duration, isEstimated, overdue, task.PriorityLabel));
            cursor = endAt.DateTime;
            used += duration;
            focusMinutes += duration;
        }

        return new DaySchedule(date, blocks, unscheduled, used, available, estimatedCount);
    }
}
