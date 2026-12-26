using System.Globalization;

namespace Patchbay.Services;

public sealed record ImportResult(int Added, int AlreadyThere, List<string> Problems);

/// <summary>Adds equipment from a CSV file with the same columns as the download. It is all or nothing.</summary>
public sealed class AssetImport(Db db, AssetService assets, UserService users)
{
    public const int MaxRows = 1000;
    private static readonly string[] DateFormats = ["yyyy-MM-dd", "dd/MM/yyyy", "d/M/yyyy"];

    public ImportResult Run(string csv, long by)
    {
        // The line number is kept so a problem can be found in the spreadsheet. Line 1 holds the headings.
        var rows = Csv.Read(csv).Select((cells, i) => (Cells: cells, Line: i + 1)).Where(r => r.Cells.Any(c => c != "")).ToList();
        if (rows.Count < 2) throw new RuleException("The file has no equipment in it. Put headings in the first row and one item in each row below.");
        if (rows.Count - 1 > MaxRows) throw new RuleException($"Import up to {MaxRows} items at a time.");

        var headings = rows[0].Cells.Select(h => h.ToLowerInvariant()).ToList();
        foreach (var needed in new[] { "tag", "name", "type" })
            if (!headings.Contains(needed)) throw new RuleException($"The first row needs a heading called \"{char.ToUpper(needed[0])}{needed[1..]}\".");

        var people = users.Active();
        var existing = assets.Search(new AssetFilter()).Select(a => a.Tag).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var (items, problems, alreadyThere) = (new List<(int Line, Asset Asset)>(), new List<string>(), 0);

        foreach (var (cells, line) in rows.Skip(1))
        {
            // The download puts ' in front of text that looks like a formula. Take it off again.
            string Get(string heading) => headings.IndexOf(heading) is >= 0 and var i && i < cells.Length
                ? cells[i].Length > 1 && cells[i][0] == '\'' && "=+-@".Contains(cells[i][1]) ? cells[i][1..] : cells[i] : "";
            void Problem(string text) => problems.Add($"Line {line}: {text}");

            if (existing.Contains(Get("tag"))) { alreadyThere++; continue; }
            var asset = new Asset { Tag = Get("tag"), Name = Get("name"), Serial = Get("serial"), Location = Get("location"), Notes = Get("notes") };

            if (Enum.GetValues<AssetKind>().Where(k => Labels.Of(k).Equals(Get("type"), StringComparison.OrdinalIgnoreCase)).ToList() is [var kind]) asset.Kind = kind;
            else Problem($"\"{Get("type")}\" isn't a type. Use {string.Join(", ", Enum.GetValues<AssetKind>().Select(k => Labels.Of(k)))}.");

            if (Get("owner") is { Length: > 0 } owner)
            {
                var matches = people.Where(p => p.Email.Equals(owner, StringComparison.OrdinalIgnoreCase) || p.Name.Equals(owner, StringComparison.OrdinalIgnoreCase)).ToList();
                if (matches.Count == 1) asset.OwnerId = matches[0].Id;
                else Problem(matches.Count == 0 ? $"nobody called \"{owner}\" is in Patchbay." : $"more than one person is called \"{owner}\". Use their email address.");
            }

            if (Get("status") == "") asset.Status = asset.OwnerId is null ? AssetStatus.InStock : AssetStatus.InUse;
            else if (Enum.GetValues<AssetStatus>().Where(s => Labels.Of(s).Equals(Get("status"), StringComparison.OrdinalIgnoreCase)).ToList() is [var status]) asset.Status = status;
            else Problem($"\"{Get("status")}\" isn't a status. Use {string.Join(", ", Enum.GetValues<AssetStatus>().Select(s => Labels.Of(s)))}.");

            DateOnly? Date(string heading)
            {
                if (Get(heading) == "") return null;
                if (DateOnly.TryParseExact(Get(heading), DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) return date;
                Problem($"\"{Get(heading)}\" isn't a date. Write it like 2026-12-31 or 31/12/2026.");
                return null;
            }
            asset.PurchasedOn = Date("purchased");
            asset.WarrantyUntil = Date("warranty until");
            items.Add((line, asset));
        }

        if (problems.Count > 0) return new ImportResult(0, alreadyThere, problems);
        try
        {
            db.Transaction(() =>
            {
                foreach (var (line, asset) in items)
                    try { assets.Save(asset, by); }
                    catch (RuleException e) { throw new RuleException($"Line {line}: {e.Message}"); }
            });
        }
        catch (RuleException e) { return new ImportResult(0, alreadyThere, [e.Message]); }
        return new ImportResult(items.Count, alreadyThere, []);
    }
}
