using Microsoft.AspNetCore.Mvc;

namespace Patchbay.Pages.Tickets;

public sealed class DetailsModel(CurrentUser me, TicketService tickets, SettingsService settings, UserService users, AssetService assets, AttachmentStore files, NotificationService notify, TimeProvider clock) : AppPage(me)
{
    public Ticket Ticket { get; private set; } = null!;
    public List<TicketEvent> Events { get; private set; } = [];
    public List<Attachment> Files { get; private set; } = [];
    public List<Ticket> Merged { get; private set; } = [];
    public List<string> Tags { get; private set; } = [];
    public List<User> Agents { get; private set; } = [];
    public List<Category> Categories { get; private set; } = [];
    public List<Asset> Assets { get; private set; } = [];
    public List<CannedReply> Canned { get; private set; } = [];
    public User Requester { get; private set; } = null!;
    public DateTime Now => clock.GetUtcNow().UtcDateTime;
    public bool IsMine => Ticket.RequesterId == Me.Id;

    public IActionResult OnGet(long id)
    {
        if (tickets.Find(id, Me.User) is not { } ticket) return NotFound();
        Ticket = ticket;
        Events = tickets.Events(id, Me.User);
        Files = files.For(id, Me.IsAgent);
        Requester = users.Find(ticket.RequesterId)!;
        notify.MarkReadByUrl(Me.Id, $"/tickets/{id}");
        if (Me.IsAgent)
        {
            Merged = tickets.MergedInto(id);
            Tags = tickets.Tags(id);
            Agents = users.Agents();
            Categories = settings.Categories(true);
            Assets = assets.Search(new AssetFilter());
            Canned = settings.CannedReplies();
        }
        return Page();
    }

    private string Here(long id) => $"/tickets/{id}";

    public async Task<IActionResult> OnPostReplyAsync(long id, string? body, bool note, int minutes, string? then, List<IFormFile> attachments)
    {
        try
        {
            files.Check(attachments);
            var eventId = tickets.Reply(id, Me.User, body ?? "", note, minutes);
            await files.Save(id, eventId, attachments);
            if (then == "wait" && Me.IsAgent && !note) tickets.SetStatus(id, TicketStatus.Waiting, Me.User);
            Toast(note && Me.IsAgent ? "Note added" : "Reply sent");
        }
        catch (RuleException e) { Toast(e.Message, true); }
        return LocalRedirect(Here(id) + "#latest");
    }

    public IActionResult OnPostStatus(long id, TicketStatus to, string? resolution) =>
        Do(() => tickets.SetStatus(id, to, Me.User, resolution), to switch { TicketStatus.Resolved => "Ticket resolved", TicketStatus.Closed => "Ticket closed", _ => "Status changed" }, Here(id));

    public IActionResult OnPostAssign(long id, long? assignee) => Do(() => tickets.Assign(id, assignee, Me.User), "Owner changed", Here(id));

    public IActionResult OnPostEdit(long id, Level impact, Level urgency, long category, long? asset, string? tags) =>
        Do(() => tickets.EditDetails(id, impact, urgency, category, asset, tags ?? "", Me.User), "Details saved", Here(id));

    public IActionResult OnPostMerge(long id, string? into)
    {
        var number = (into ?? "").Trim().TrimStart('T', 't').TrimStart('-');
        return long.TryParse(number, out var target)
            ? Do(() => tickets.Merge(id, target, Me.User), $"Merged into T-{target}", $"/tickets/{target}", Here(id))
            : Do(() => throw new RuleException("Enter a ticket number, like T-42."), "", Here(id));
    }

    public IActionResult OnPostRate(long id, int rating, string? comment) => Do(() => tickets.Rate(id, rating, comment ?? "", Me.User), "Thanks for your rating", Here(id));
}
