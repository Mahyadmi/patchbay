using System.Globalization;

namespace Patchbay.Services;

public sealed class SettingsService(Db db, AuditService audit)
{
    private string Get(string key) => db.First<string>("SELECT value FROM settings WHERE key = @key", new { key }) ?? "";

    private void Set(string key, string value) =>
        db.Execute("INSERT INTO settings (key, value) VALUES (@key, @value) ON CONFLICT(key) DO UPDATE SET value = @value", new { key, value });

    private string? _company;
    public string Company => _company ??= Get("company");

    private WorkingHours? _hours;
    public WorkingHours Hours => _hours ??= new WorkingHours(
        TimeOnly.ParseExact(Get("day_start"), "HH:mm", CultureInfo.InvariantCulture),
        TimeOnly.ParseExact(Get("day_end"), "HH:mm", CultureInfo.InvariantCulture),
        Get("work_days").Split(',').Select(d => (DayOfWeek)int.Parse(d)).ToHashSet(),
        TimeZoneInfo.Local);

    public void SaveGeneral(string company, TimeOnly start, TimeOnly end, int[] days, long by)
    {
        if (string.IsNullOrWhiteSpace(company)) throw new RuleException("Enter your company name.");
        if (end <= start) throw new RuleException("Closing time must be later than opening time.");
        days = days.Where(d => d is >= 0 and <= 6).Distinct().Order().ToArray();
        if (days.Length == 0) throw new RuleException("Choose at least one working day.");
        db.Transaction(() =>
        {
            Set("company", company.Trim());
            Set("day_start", start.ToString("HH:mm", CultureInfo.InvariantCulture));
            Set("day_end", end.ToString("HH:mm", CultureInfo.InvariantCulture));
            Set("work_days", string.Join(',', days));
            audit.Log("Settings changed", "Company and opening hours", by);
        });
        (_company, _hours) = (null, null);
    }

    public List<SlaTarget> Targets() => db.Query<SlaTarget>("SELECT * FROM sla_targets ORDER BY resolve_minutes");
    public SlaTarget Target(Priority p) => db.First<SlaTarget>("SELECT * FROM sla_targets WHERE priority = @p", new { p })!;

    public void SaveTarget(Priority priority, int response, int resolve, long by)
    {
        if (response < 5 || resolve < response || resolve > 60_000)
            throw new RuleException("Targets must be at least 5 minutes, with the fix time no shorter than the first reply.");
        db.Execute("UPDATE sla_targets SET response_minutes = @response, resolve_minutes = @resolve WHERE priority = @priority",
            new { priority, response, resolve });
        audit.Log("Targets changed", $"{priority}: reply {response} min, fix {resolve} min", by);
    }

    public List<Category> Categories(bool includeHidden = false) =>
        db.Query<Category>("SELECT * FROM categories WHERE is_active = 1 OR @includeHidden = 1 ORDER BY id", new { includeHidden });

    public void SaveCategory(long? id, string name, string hint, bool active, long by)
    {
        name = name.Trim();
        if (name.Length is 0 or > 40) throw new RuleException("Enter a category name of up to 40 characters.");
        if (db.Count("SELECT COUNT(*) FROM categories WHERE name = @name AND id <> @id", new { name, id = id ?? 0 }) > 0)
            throw new RuleException("There is already a category with that name.");
        if (id is null)
            db.Insert("INSERT INTO categories (name, icon, hint) VALUES (@name, 'folder', @hint)", new { name, hint = hint.Trim() });
        else
        {
            if (!active && db.Count("SELECT COUNT(*) FROM categories WHERE is_active = 1 AND id <> @id", new { id }) == 0)
                throw new RuleException("Keep at least one category visible.");
            db.Execute("UPDATE categories SET name = @name, hint = @hint, is_active = @active WHERE id = @id", new { id, name, hint = hint.Trim(), active });
        }
        audit.Log("Category saved", name, by);
    }

    public List<CannedReply> CannedReplies() => db.Query<CannedReply>("SELECT * FROM canned_replies ORDER BY title");

    public void SaveCannedReply(long? id, string title, string body)
    {
        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(body))
            throw new RuleException("A saved reply needs a title and some text.");
        var args = new { id = id ?? 0, title = title.Trim(), body = body.Trim() };
        if (id is null) db.Insert("INSERT INTO canned_replies (title, body) VALUES (@title, @body)", args);
        else db.Execute("UPDATE canned_replies SET title = @title, body = @body WHERE id = @id", args);
    }

    public void DeleteCannedReply(long id) => db.Execute("DELETE FROM canned_replies WHERE id = @id", new { id });
}
