namespace Patchbay.Services;

public sealed class DayCount { public DateOnly Day { get; set; } public int Opened { get; set; } public int Resolved { get; set; } }
public sealed class NameCount { public string Name { get; set; } = ""; public int Count { get; set; } }

public sealed class AgentRow
{
    public string Name { get; set; } = "";
    public int Open { get; set; }
    public int Resolved { get; set; }
    public int OnTime { get; set; }
    public int Minutes { get; set; }
    public double? Rating { get; set; }
}

public sealed class Totals
{
    public int Opened { get; set; }
    public int Resolved { get; set; }
    public int OnTime { get; set; }
    public double? Rating { get; set; }
    public int Rated { get; set; }
    public int? OnTimePercent => Resolved == 0 ? null : (int)Math.Round(100.0 * OnTime / Resolved);
}

public sealed class ReportService(Db db, SettingsService settings, TimeProvider clock)
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    /// <summary>The start, in UTC, of the first of the last <paramref name="days"/> local days, counting today.</summary>
    private DateTime Since(int days) => TimeZoneInfo.ConvertTimeToUtc(
        DateTime.SpecifyKind(clock.GetLocalNow().Date.AddDays(1 - days), DateTimeKind.Unspecified), TimeZoneInfo.Local);

    /// <summary>Every open ticket, most urgent deadline first. This fills the patch panel.</summary>
    public List<Ticket> OpenTickets() => db.Query<Ticket>("""
        SELECT t.*, r.name AS requester_name, a.name AS assignee_name, c.name AS category_name
        FROM tickets t JOIN users r ON r.id = t.requester_id JOIN categories c ON c.id = t.category_id LEFT JOIN users a ON a.id = t.assignee_id
        WHERE t.status IN ('New','InProgress','Waiting') ORDER BY t.due_at
        """);

    public Totals Period(int days) => db.First<Totals>("""
        SELECT (SELECT COUNT(*) FROM tickets WHERE created_at >= @since AND merged_into_id IS NULL) AS opened,
               COUNT(*) AS resolved, COALESCE(SUM(resolved_at <= due_at), 0) AS on_time, AVG(rating) AS rating, COUNT(rating) AS rated
        FROM tickets WHERE resolved_at >= @since AND merged_into_id IS NULL
        """, new { since = Since(days) })!;

    public List<DayCount> Daily(int days)
    {
        var since = Since(days);
        Dictionary<DateOnly, int> CountBy(string column) => db.Query<DateTime>($"SELECT {column} FROM tickets WHERE {column} >= @since AND merged_into_id IS NULL", new { since })
            .GroupBy(d => DateOnly.FromDateTime(d.ToLocalTime())).ToDictionary(g => g.Key, g => g.Count());
        var (opened, resolved) = (CountBy("created_at"), CountBy("resolved_at"));
        var first = DateOnly.FromDateTime(clock.GetLocalNow().DateTime).AddDays(1 - days);
        return Enumerable.Range(0, days).Select(i => first.AddDays(i))
            .Select(d => new DayCount { Day = d, Opened = opened.GetValueOrDefault(d), Resolved = resolved.GetValueOrDefault(d) }).ToList();
    }

    public List<NameCount> ByCategory(int days) => db.Query<NameCount>("""
        SELECT c.name, COUNT(*) AS count FROM tickets t JOIN categories c ON c.id = t.category_id
        WHERE t.created_at >= @since GROUP BY c.id ORDER BY count DESC
        """, new { since = Since(days) });

    public List<AgentRow> ByAgent(int days) => db.Query<AgentRow>("""
        SELECT u.name,
            (SELECT COUNT(*) FROM tickets t WHERE t.assignee_id = u.id AND t.status IN ('New','InProgress','Waiting')) AS open,
            (SELECT COUNT(*) FROM tickets t WHERE t.assignee_id = u.id AND t.resolved_at >= @since AND t.merged_into_id IS NULL) AS resolved,
            (SELECT COUNT(*) FROM tickets t WHERE t.assignee_id = u.id AND t.resolved_at >= @since AND t.merged_into_id IS NULL AND t.resolved_at <= t.due_at) AS on_time,
            (SELECT COALESCE(SUM(minutes_spent), 0) FROM ticket_events e WHERE e.user_id = u.id AND e.created_at >= @since) AS minutes,
            (SELECT AVG(rating) FROM tickets t WHERE t.assignee_id = u.id AND t.resolved_at >= @since AND t.merged_into_id IS NULL) AS rating
        FROM users u WHERE u.is_active = 1 AND u.role IN ('Agent','Admin') ORDER BY resolved DESC, u.name
        """, new { since = Since(days) });

    /// <summary>Average working time from raising a ticket to the first reply, in minutes.</summary>
    public double? AverageResponse(int days)
    {
        var rows = db.Query<Ticket>("SELECT created_at, responded_at FROM tickets WHERE responded_at >= @since", new { since = Since(days) });
        return rows.Count == 0 ? null : rows.Average(t => settings.Hours.MinutesBetween(t.CreatedAt, t.RespondedAt!.Value));
    }
}
