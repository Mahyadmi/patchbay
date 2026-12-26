using Microsoft.AspNetCore.Mvc;

namespace Patchbay.Pages.Assets;

public sealed class DetailsModel(CurrentUser me, AssetService assets) : AppPage(me)
{
    public Asset Asset { get; private set; } = null!;
    public List<Ticket> History { get; private set; } = [];

    public IActionResult OnGet(long id)
    {
        if (assets.Find(id) is not { } asset) return NotFound();
        (Asset, History) = (asset, assets.History(id));
        return Page();
    }
}
