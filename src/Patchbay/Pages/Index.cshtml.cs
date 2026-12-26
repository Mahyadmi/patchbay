namespace Patchbay.Pages;

public sealed class IndexModel(CurrentUser me, ReportService reports, TicketService tickets, AssetService assets, ArticleService articles, SettingsService settings, TimeProvider clock) : AppPage(me)
{
    public DateTime Now { get; private set; }

    // For the IT team
    public List<Ticket> Open { get; private set; } = [];
    public Totals Week { get; private set; } = new();
    public List<DayCount> Daily { get; private set; } = [];
    public List<Ticket> Mine { get; private set; } = [];
    public List<Ticket> Unassigned { get; private set; } = [];
    public Dictionary<SlaState, int> States { get; private set; } = [];

    // For staff
    public List<Ticket> MyTickets { get; private set; } = [];
    public List<Asset> MyEquipment { get; private set; } = [];
    public List<Article> Guides { get; private set; } = [];
    public List<Category> Categories { get; private set; } = [];

    public void OnGet()
    {
        Now = clock.GetUtcNow().UtcDateTime;
        if (Me.IsAgent)
        {
            Open = reports.OpenTickets();
            States = Open.GroupBy(t => t.Sla(Now)).ToDictionary(g => g.Key, g => g.Count());
            Week = reports.Period(7);
            Daily = reports.Daily(30);
            Mine = Open.Where(t => t.AssigneeId == Me.Id).Take(6).ToList();
            Unassigned = Open.Where(t => t.AssigneeId is null).Take(6).ToList();
        }
        else
        {
            MyTickets = tickets.Search(new TicketFilter { View = "all" }, Me.User, 5).Items;
            MyEquipment = assets.OwnedBy(Me.Id);
            Guides = articles.Search(null, null, Me.User, 5);
            Categories = settings.Categories();
        }
    }

    public int Count(SlaState state) => States.GetValueOrDefault(state);
}
