using Microsoft.AspNetCore.Mvc;

namespace Patchbay.Pages.Tickets;

public sealed class NewModel(CurrentUser me, TicketService tickets, SettingsService settings, UserService users, AssetService assets, AttachmentStore files) : AppPage(me)
{
    [BindProperty] public string? Title { get; set; }
    [BindProperty] public string? Description { get; set; }
    [BindProperty] public long? Category { get; set; }
    [BindProperty] public long? Asset { get; set; }
    [BindProperty] public long? Requester { get; set; }
    [BindProperty] public Level Impact { get; set; } = Level.Low;
    [BindProperty] public Level Urgency { get; set; } = Level.Low;

    public List<Category> Categories { get; private set; } = [];
    public List<Asset> Assets { get; private set; } = [];
    public List<User> People { get; private set; } = [];

    public void OnGet(string? title, long? category, long? asset, long? requester)
    {
        (Title, Category, Asset, Requester) = (title, category, asset, requester);
        Load();
    }

    private void Load()
    {
        Categories = settings.Categories();
        Assets = Me.IsAgent ? assets.Search(new AssetFilter()).Where(a => a.Status != AssetStatus.Retired).ToList() : assets.OwnedBy(Me.Id);
        if (Me.IsAgent) People = users.Active();
    }

    public async Task<IActionResult> OnPostAsync(List<IFormFile> attachments)
    {
        try
        {
            AttachmentStore.Check(attachments);
            var id = tickets.Create(new NewTicket(Title ?? "", Description ?? "", Category ?? 0, Impact, Urgency, Requester ?? Me.Id, Asset), Me.User);
            await files.Save(id, null, attachments);
            Toast($"Ticket T-{id} raised");
            return Redirect($"/tickets/{id}");
        }
        catch (RuleException e)
        {
            ModelState.AddModelError("", e.Message);
            Load();
            return Page();
        }
    }
}
