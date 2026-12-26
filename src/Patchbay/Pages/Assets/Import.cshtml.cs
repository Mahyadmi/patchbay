using System.Text;
using Microsoft.AspNetCore.Mvc;

namespace Patchbay.Pages.Assets;

public sealed class ImportModel(CurrentUser me, AssetImport import) : AppPage(me)
{
    private const long MaxBytes = 1024 * 1024;
    public List<string> Problems { get; private set; } = [];

    public void OnGet() { }

    public IActionResult OnGetTemplate() => File(Csv.Build(
        ["Tag", "Name", "Type", "Status", "Serial", "Location", "Owner", "Purchased", "Warranty until", "Notes"],
        [["LAP-101", "Dell Latitude 5450", "Laptop", "In stock", "ABC1234", "IT cupboard", "", new DateOnly(2026, 1, 15), new DateOnly(2029, 1, 15), "Example row, delete it"]]),
        "text/csv", "equipment-template.csv");

    public async Task<IActionResult> OnPostAsync(IFormFile? file)
    {
        try
        {
            if (file is null || file.Length == 0) throw new RuleException("Choose a CSV file first.");
            if (!file.FileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)) throw new RuleException("Choose a CSV file. In Excel, use File, Save As, then CSV UTF-8.");
            if (file.Length > MaxBytes) throw new RuleException("That file is larger than 1 MB. Split it into smaller ones.");
            using var reader = new StreamReader(file.OpenReadStream(), Encoding.UTF8);
            var result = import.Run(await reader.ReadToEndAsync(), Me.Id);
            if (result.Problems.Count > 0) { Problems = result.Problems; return Page(); }
            Toast($"{result.Added} added" + (result.AlreadyThere > 0 ? $", {result.AlreadyThere} already here and left alone" : ""));
            return Redirect("/assets");
        }
        catch (RuleException e) { ModelState.AddModelError("", e.Message); return Page(); }
    }
}
