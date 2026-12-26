using System.Text;

namespace Patchbay.Services;

public static class Csv
{
    public static byte[] Build(string[] headers, IEnumerable<object?[]> rows)
    {
        var text = new StringBuilder();
        text.AppendJoin(',', headers.Select(Cell)).Append("\r\n");
        foreach (var row in rows) text.AppendJoin(',', row.Select(Cell)).Append("\r\n");
        // The byte-order mark makes Excel read accented letters correctly.
        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(text.ToString())];
    }

    /// <summary>Reads a CSV file, including quoted cells with commas and line breaks. Excel in some countries uses semicolons, so both work.</summary>
    public static List<string[]> Read(string text)
    {
        text = text.TrimStart('\uFEFF');
        var firstLine = text.Split('\n', 2)[0];
        var separator = firstLine.Count(c => c == ';') > firstLine.Count(c => c == ',') ? ';' : ',';
        var (rows, row, cell, quoted) = (new List<string[]>(), new List<string>(), new StringBuilder(), false);

        void EndCell() { row.Add(cell.ToString().Trim()); cell.Clear(); }
        void EndRow() { EndCell(); rows.Add([.. row]); row.Clear(); }

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c != '"') cell.Append(c);
                else if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                else quoted = false;
            }
            else if (c == '"' && cell.ToString().Trim() == "") { cell.Clear(); quoted = true; }
            else if (c == separator) EndCell();
            else if (c == '\n') EndRow();
            else if (c != '\r') cell.Append(c);
        }
        if (cell.Length > 0 || row.Count > 0) EndRow();
        return rows;
    }

    private static string Cell(object? value)
    {
        var s = value switch
        {
            null => "",
            DateTime d => d.ToLocalTime().ToString("yyyy-MM-dd HH:mm"),
            DateOnly d => d.ToString("yyyy-MM-dd"),
            _ => value.ToString() ?? ""
        };
        // Stops a title such as "=HYPERLINK(...)" from running as a formula in Excel.
        if (value is string && s.Length > 0 && "=+-@\t\r".Contains(s[0])) s = "'" + s;
        return s.AsSpan().IndexOfAny(",\"\r\n") >= 0 ? $"\"{s.Replace("\"", "\"\"")}\"" : s;
    }
}
