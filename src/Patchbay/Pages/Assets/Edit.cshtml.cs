using Microsoft.AspNetCore.Mvc;

namespace Patchbay.Pages.Assets;

public sealed class EditModel(CurrentUser me, AssetService assets, UserService users) : AppPage(me)
{
    public Asset Asset { get; private set; } = new() { Status = AssetStatus.InStock };
    public List<User> People { get; private set; } = [];

    public IActionResult OnGet(long? id)
    {
        if (id is { } i)
        {
            if (assets.Find(i) is not { } asset) return NotFound();
            Asset = asset;
        }
        People = users.Active();
        return Page();
    }

    public IActionResult OnPost(long? id, string? tag, string? name, AssetKind kind, AssetStatus status, string? serial, string? location, long? owner, DateOnly? purchased, DateOnly? warranty, string? notes)
    {
        Asset = new Asset
        {
            Id = id ?? 0, Tag = tag ?? "", Name = name ?? "", Kind = kind, Status = status, Serial = serial?.Trim() ?? "", Location = location?.Trim() ?? "",
            OwnerId = owner, PurchasedOn = purchased, WarrantyUntil = warranty, Notes = notes?.Trim() ?? ""
        };
        try
        {
            if (id is { } i && assets.Find(i) is null) return NotFound();
            var saved = assets.Save(Asset, Me.Id);
            Toast("Equipment saved");
            return Redirect($"/assets/{saved}");
        }
        catch (RuleException e)
        {
            ModelState.AddModelError("", e.Message);
            People = users.Active();
            return Page();
        }
    }
}
