using System.Text;
using Patchbay.Domain;
using Patchbay.Services;

namespace Patchbay.Tests;

public sealed class WorkingHoursTests
{
    private static readonly TimeZoneInfo London = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");
    private static readonly WorkingHours Hours = new(new TimeOnly(8, 0), new TimeOnly(18, 0),
        new HashSet<DayOfWeek> { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday }, London);
    private static DateTime Utc(int month, int day, int hour, int minute = 0) => new(2026, month, day, hour, minute, 0, DateTimeKind.Utc);

    [Test] public void Time_inside_one_day() => Check.Equal(Utc(3, 4, 12), Hours.Add(Utc(3, 4, 10), 120));
    [Test] public void Friday_evening_rolls_over_to_Monday() => Check.Equal(Utc(3, 9, 11), Hours.Add(Utc(3, 6, 17), 240));
    [Test] public void Weekend_ticket_starts_on_Monday() => Check.Equal(Utc(3, 9, 8, 15), Hours.Add(Utc(3, 7, 14), 15));
    [Test] public void Spring_clock_change_is_handled() => Check.Equal(Utc(3, 30, 8), Hours.Add(Utc(3, 27, 17), 120)); // 09:00 in London is 08:00 UTC
    [Test] public void Counts_only_open_minutes() => Check.Equal(120d, Hours.MinutesBetween(Utc(3, 6, 17), Utc(3, 9, 9)));
    [Test] public void Nothing_passes_overnight() => Check.Equal(0d, Hours.MinutesBetween(Utc(3, 4, 19), Utc(3, 5, 7)));
}

public sealed class SmallRuleTests
{
    [Test] public void Priority_matrix()
    {
        Check.Equal(Priority.Critical, PriorityRules.From(Level.High, Level.High));
        Check.Equal(Priority.High, PriorityRules.From(Level.High, Level.Medium));
        Check.Equal(Priority.Medium, PriorityRules.From(Level.Low, Level.High));
        Check.Equal(Priority.Low, PriorityRules.From(Level.Low, Level.Low));
    }

    [Test] public void Csv_quotes_and_blocks_formulas()
    {
        var text = Encoding.UTF8.GetString(Csv.Build(["A", "B"], [["=1+1", "say \"hi\", ok"]]));
        Check.True(text.Contains("'=1+1,\"say \"\"hi\"\", ok\""), text);
    }

    private static string Html(string markdown)
    {
        using var writer = new StringWriter();
        Markdown.Render(markdown).WriteTo(writer, System.Text.Encodings.Web.HtmlEncoder.Default);
        return writer.ToString();
    }

    [Test] public void Markdown_formats_text() => Check.Equal("<p><strong>Hi</strong></p><ol><li>One</li><li>Two</li></ol>", Html("**Hi**\n1. One\n2. Two"));
    [Test] public void Markdown_cannot_inject_html() => Check.True(!Html("<script>alert(1)</script> `<b>`").Contains("<script") && !Html("`<b>`").Contains("<b>"), "HTML got through");
    [Test] public void Markdown_refuses_script_links() => Check.True(!Html("[x](javascript:alert(1)) [y](//evil.example)").Contains("href"), "Unsafe link got through");
    [Test] public void Markdown_links_cannot_break_out() => Check.True(!Html("[x](https://a.example/\"onmouseover=\"alert(1))").Contains("\"onmouseover"), "Attribute got through");
}
