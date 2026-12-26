using Microsoft.AspNetCore.Mvc;

namespace Patchbay.Pages.Assets;

public sealed class IndexModel(CurrentUser me, AssetService assets) : AppPage(me)
{
    [BindProperty(SupportsGet = true)] public AssetFilter Filter { get; set; } = new();
    public List<Asset> Items { get; private set; } = [];
    public DateOnly Today { get; } = DateOnly.FromDateTime(DateTime.Now);
    public void OnGet() => Items = assets.Search(Filter);
}
