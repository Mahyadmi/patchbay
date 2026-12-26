namespace Patchbay.Domain;

/// <summary>A message that is safe to show to the person using the app.</summary>
public sealed class RuleException(string message) : Exception(message);

public enum SlaState { OnTrack, DueSoon, Overdue, Paused, Done }

public static class PriorityRules
{
    /// <summary>The standard ITIL matrix: how many people are affected × how soon it matters.</summary>
    public static Priority From(Level impact, Level urgency) => ((int)impact + (int)urgency) switch
    {
        4 => Priority.Critical,
        3 => Priority.High,
        2 => Priority.Medium,
        _ => Priority.Low
    };
}

public static class StatusRules
{
    private static readonly Dictionary<TicketStatus, TicketStatus[]> Allowed = new()
    {
        [TicketStatus.New] = [TicketStatus.InProgress, TicketStatus.Waiting, TicketStatus.Resolved],
        [TicketStatus.InProgress] = [TicketStatus.Waiting, TicketStatus.Resolved],
        [TicketStatus.Waiting] = [TicketStatus.InProgress, TicketStatus.Resolved],
        [TicketStatus.Resolved] = [TicketStatus.InProgress, TicketStatus.Closed],
        [TicketStatus.Closed] = [TicketStatus.InProgress]
    };

    public static IReadOnlyList<TicketStatus> NextFrom(TicketStatus status) => Allowed[status];
    public static bool CanMove(TicketStatus from, TicketStatus to) => Allowed[from].Contains(to);
}

public static class SlaRules
{
    /// <summary>Less than this long before the deadline counts as "due soon".</summary>
    public static readonly TimeSpan SoonWindow = TimeSpan.FromHours(2);

    public static SlaState StateOf(Ticket t, DateTime now)
    {
        if (t.ResolvedAt is { } resolved) return resolved > t.DueAt ? SlaState.Overdue : SlaState.Done;
        if (t.Status == TicketStatus.Waiting) return SlaState.Paused;
        if (now > t.DueAt) return SlaState.Overdue;
        return t.DueAt - now <= SoonWindow ? SlaState.DueSoon : SlaState.OnTrack;
    }
}

/// <summary>
/// Counts time only while the helpdesk is open. A 4-hour target on a ticket raised at
/// 17:00 on Friday is therefore due on Monday, not on Friday night.
/// </summary>
public sealed record WorkingHours(TimeOnly Start, TimeOnly End, IReadOnlySet<DayOfWeek> Days, TimeZoneInfo Zone)
{
    public DateTime Add(DateTime fromUtc, double minutes)
    {
        var left = TimeSpan.FromMinutes(minutes);
        foreach (var (open, close) in Windows(fromUtc))
        {
            var start = open > fromUtc ? open : fromUtc;
            if (start >= close) continue;
            if (close - start >= left) return start + left;
            left -= close - start;
        }
        throw new InvalidOperationException("No working time is configured.");
    }

    public double MinutesBetween(DateTime fromUtc, DateTime toUtc)
    {
        double total = 0;
        foreach (var (open, close) in Windows(fromUtc))
        {
            if (open >= toUtc) break;
            var start = open > fromUtc ? open : fromUtc;
            var end = close < toUtc ? close : toUtc;
            if (end > start) total += (end - start).TotalMinutes;
        }
        return total;
    }

    /// <summary>Opening periods in UTC, day by day, so clock changes are handled.</summary>
    private IEnumerable<(DateTime Open, DateTime Close)> Windows(DateTime fromUtc)
    {
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(fromUtc, Zone));
        for (var i = 0; i < 3660; i++, day = day.AddDays(1))
            if (Days.Contains(day.DayOfWeek)) yield return (ToUtc(day, Start), ToUtc(day, End));
    }

    private DateTime ToUtc(DateOnly day, TimeOnly time)
    {
        var local = day.ToDateTime(time, DateTimeKind.Unspecified);
        if (Zone.IsInvalidTime(local)) local = local.AddHours(1);
        return TimeZoneInfo.ConvertTimeToUtc(local, Zone);
    }
}
