using System.Net;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace Patchbay;

/// <summary>&lt;icon name="wifi" /&gt; draws one icon from the shared sprite file.</summary>
public sealed class IconTagHelper : TagHelper
{
    public string Name { get; set; } = "";

    public static string Svg(string name, string css = "icon") =>
        $"<svg class=\"{css}\" aria-hidden=\"true\"><use href=\"/icons/sprite.svg#{WebUtility.HtmlEncode(name)}\"/></svg>";

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        output.TagName = null;
        output.Content.SetHtmlContent(Svg(Name));
    }
}

public abstract class BadgeTagHelper : TagHelper
{
    protected static void Write(TagHelperOutput output, string css, string html)
    {
        output.TagName = "span";
        output.TagMode = TagMode.StartTagAndEndTag;
        output.Attributes.SetAttribute("class", css);
        output.Content.SetHtmlContent(html);
    }
}

[HtmlTargetElement("status-badge")]
public sealed class StatusBadgeTagHelper : BadgeTagHelper
{
    public TicketStatus Value { get; set; }
    public override void Process(TagHelperContext context, TagHelperOutput output) =>
        Write(output, $"status status-{Value.ToString().ToLowerInvariant()}", Labels.Of(Value));
}

/// <summary>Signal-strength bars plus the word, so priority never depends on colour alone.</summary>
[HtmlTargetElement("priority-badge")]
public sealed class PriorityBadgeTagHelper : BadgeTagHelper
{
    public Priority Value { get; set; }
    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        var bars = string.Concat(Enumerable.Range(0, 4).Select(i => $"<i class=\"{(i <= (int)Value ? "on" : "")}\"></i>"));
        Write(output, $"priority priority-{Value.ToString().ToLowerInvariant()}", $"<span class=\"bars\" aria-hidden=\"true\">{bars}</span>{Value}");
    }
}

/// <summary>Shows how a ticket stands against its deadline.</summary>
[HtmlTargetElement("sla-badge")]
public sealed class SlaBadgeTagHelper(TimeProvider clock) : BadgeTagHelper
{
    public Ticket Ticket { get; set; } = null!;

    public static string Text(Ticket t, DateTime now) => t.Sla(now) switch
    {
        SlaState.Paused => "Paused",
        SlaState.Done => "On time",
        SlaState.Overdue when t.ResolvedAt is not null => "Late",
        SlaState.Overdue => $"{Labels.Duration((now - t.DueAt).TotalMinutes)} over",
        _ => $"{Labels.Duration((t.DueAt - now).TotalMinutes)} left"
    };

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        output.Attributes.SetAttribute("title", $"Due {Ticket.DueAt.ToLocalTime():ddd d MMM, HH:mm}");
        Write(output, $"sla sla-{Ticket.Sla(now).ToString().ToLowerInvariant()}", $"<i class=\"led\" aria-hidden=\"true\"></i>{Text(Ticket, now)}");
    }
}

public sealed class AvatarTagHelper : BadgeTagHelper
{
    public string? Name { get; set; }
    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        var words = (Name ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var initials = words.Length == 0 ? "?" : words.Length == 1 ? words[0][..1] : $"{words[0][0]}{words[^1][0]}";
        output.Attributes.SetAttribute("aria-hidden", "true");
        // The same person always gets the same colour.
        Write(output, $"avatar avatar-{(Name ?? "").Sum(c => c) % 6}", WebUtility.HtmlEncode(initials.ToUpperInvariant()));
    }
}

[HtmlTargetElement("when")]
public sealed class WhenTagHelper(TimeProvider clock) : TagHelper
{
    public DateTime Utc { get; set; }
    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        output.TagName = "time";
        output.TagMode = TagMode.StartTagAndEndTag;
        output.Attributes.SetAttribute("datetime", Utc.ToString("yyyy-MM-ddTHH:mm:ssZ"));
        output.Attributes.SetAttribute("title", Utc.ToLocalTime().ToString("dddd d MMMM yyyy, HH:mm"));
        output.Content.SetContent(Labels.Ago(Utc, clock.GetUtcNow().UtcDateTime));
    }
}
