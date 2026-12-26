namespace Patchbay.Pages;

public sealed class BoardModel(CurrentUser me, TicketService tickets, UserService users) : AppPage(me)
{
    public long? Assignee { get; private set; }
    public List<User> Agents { get; private set; } = [];
    public Dictionary<TicketStatus, List<Ticket>> Columns { get; } = [];

    public void OnGet(long? assignee)
    {
        Assignee = assignee;
        Agents = users.Agents();
        var open = tickets.Search(new TicketFilter { Assignee = assignee }, Me.User, 300).Items.ToLookup(t => t.Status);
        foreach (var status in new[] { TicketStatus.New, TicketStatus.InProgress, TicketStatus.Waiting }) Columns[status] = open[status].ToList();
        Columns[TicketStatus.Resolved] = tickets.Search(new TicketFilter { View = "resolved", Assignee = assignee }, Me.User, 20).Items;
    }
}
