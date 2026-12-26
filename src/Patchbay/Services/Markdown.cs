using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Html;

namespace Patchbay.Services;

/// <summary>
/// A small, safe subset of Markdown: headings, lists, quotes, code, bold, italics and links.
/// All text is HTML-encoded first, so nobody can inject scripts through a message.
/// </summary>
public static partial class Markdown
{
    public static IHtmlContent Render(string text)
    {
        var html = new StringBuilder();
        var paragraph = new List<string>();
        string? list = null;

        void EndParagraph()
        {
            if (paragraph.Count > 0) html.Append("<p>").AppendJoin("<br>", paragraph.Select(Inline)).Append("</p>");
            paragraph.Clear();
        }
        void EndList() { if (list is not null) html.Append($"</{list}>"); list = null; }

        var lines = text.ReplaceLineEndings("\n").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd();
            if (line.StartsWith("```"))
            {
                EndParagraph(); EndList();
                var code = new List<string>();
                while (++i < lines.Length && !lines[i].StartsWith("```")) code.Add(lines[i]);
                html.Append("<pre><code>").Append(WebUtility.HtmlEncode(string.Join('\n', code))).Append("</code></pre>");
                continue;
            }
            var bullet = BulletLine().Match(line);
            var number = NumberLine().Match(line);
            if (bullet.Success || number.Success)
            {
                EndParagraph();
                var wanted = bullet.Success ? "ul" : "ol";
                if (list != wanted) { EndList(); html.Append($"<{wanted}>"); list = wanted; }
                html.Append("<li>").Append(Inline((bullet.Success ? bullet : number).Groups[1].Value)).Append("</li>");
                continue;
            }
            EndList();
            var heading = HeadingLine().Match(line);
            if (heading.Success) { EndParagraph(); html.Append("<h3>").Append(Inline(heading.Groups[1].Value)).Append("</h3>"); }
            else if (line.StartsWith("> ")) { EndParagraph(); html.Append("<blockquote>").Append(Inline(line[2..])).Append("</blockquote>"); }
            else if (line.Length == 0) EndParagraph();
            else paragraph.Add(line);
        }
        EndParagraph(); EndList();
        return new HtmlString(html.ToString());
    }

    private static string Inline(string text)
    {
        var parts = text.Split('`');
        for (var i = 0; i < parts.Length; i++)
        {
            var safe = WebUtility.HtmlEncode(parts[i]);
            if (i % 2 == 1 && i < parts.Length - 1) { parts[i] = $"<code>{safe}</code>"; continue; }
            if (i % 2 == 1) safe = "`" + safe;
            safe = LinkText().Replace(safe, "<a href=\"$2\" rel=\"noopener noreferrer\">$1</a>");
            safe = BoldText().Replace(safe, "<strong>$1</strong>");
            parts[i] = ItalicText().Replace(safe, "<em>$1</em>");
        }
        return string.Concat(parts);
    }

    [GeneratedRegex(@"^\s*[-*]\s+(.+)$")] private static partial Regex BulletLine();
    [GeneratedRegex(@"^\s*\d+[.)]\s+(.+)$")] private static partial Regex NumberLine();
    [GeneratedRegex(@"^#{1,4}\s+(.+)$")] private static partial Regex HeadingLine();
    [GeneratedRegex(@"\[([^\]]+)\]\((https?://[^\s)]+|/[^\s/)][^\s)]*)\)")] private static partial Regex LinkText();
    [GeneratedRegex(@"\*\*(.+?)\*\*")] private static partial Regex BoldText();
    [GeneratedRegex(@"(?<![\w*])\*([^*\s][^*]*?)\*(?![\w*])")] private static partial Regex ItalicText();
}
