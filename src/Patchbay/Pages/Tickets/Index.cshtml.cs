using Microsoft.AspNetCore.Mvc;

namespace Patchbay.Pages.Tickets;

public sealed class IndexModel(CurrentUser me, TicketService tickets, SettingsService settings, UserService users) : AppPage(me)
{
    [BindProperty(SupportsGet = true)] public TicketFilter Filter { get; set; } = new();

    public List<Ticket> Items { get; private set; } = [];
    public int Total { get; private set; }
    public int Pages => Math.Max(1, (int)Math.Ceiling(Total / (double)TicketService.PageSize));
    public List<Category> Categories { get; private set; } = [];
    public List<User> Agents { get; private set; } = [];
    public List<string> Tags { get; private set; } = [];
    public bool HasFilters => Filter.Priority is not null || Filter.Category is not null || Filter.Assignee is not null || !string.IsNullOrEmpty(Filter.Q) || !string.IsNullOrEmpty(Filter.Tag);

    public (string Key, string Text)[] Views => Me.IsAgent
        ? [("open", "Open"), ("mine", "Mine"), ("unassigned", "No owner"), ("overdue", "Overdue"), ("waiting", "Waiting"), ("resolved", "Resolved"), ("closed", "Closed"), ("all", "All")]
        : [("open", "Open"), ("resolved", "Resolved"), ("closed", "Closed"), ("all", "All")];

    public void OnGet()
    {
        (Items, Total) = tickets.Search(Filter, Me.User);
        Categories = settings.Categories(true);
        if (!Me.IsAgent) return;
        Agents = users.Agents();
        Tags = tickets.AllTags();
    }

    public string Link(string? view = null, int? page = null)
    {
        var f = Filter;
        var parts = new Dictionary<string, string?>
        {
            ["view"] = view ?? f.View, ["q"] = f.Q, ["priority"] = f.Priority?.ToString(), ["category"] = f.Category?.ToString(),
            ["assignee"] = f.Assignee?.ToString(), ["tag"] = f.Tag, ["sort"] = f.Sort == "due" ? null : f.Sort, ["p"] = page is > 1 ? page.ToString() : null
        };
        return string.Join('&', parts.Where(p => !string.IsNullOrEmpty(p.Value)).Select(p => $"{p.Key}={Uri.EscapeDataString(p.Value!)}"));
    }

    public IActionResult OnPostBulk(long[] ids, string action, long? assignee, string? resolution)
    {
        if (!Me.IsAgent) return Forbid();
        var back = "/tickets?" + Link(page: Filter.P);
        if (ids.Length == 0) { Toast("Select at least one ticket first.", true); return LocalRedirect(back); }
        var (done, problem) = (0, "");
        foreach (var id in ids.Distinct().Take(TicketService.PageSize))
        {
            try
            {
                if (action == "assign") tickets.Assign(id, assignee, Me.User);
                else if (action == "resolve") tickets.SetStatus(id, TicketStatus.Resolved, Me.User, resolution);
                else if (action == "close") tickets.SetStatus(id, TicketStatus.Closed, Me.User);
                done++;
            }
            catch (RuleException e) { problem = $"T-{id}: {e.Message}"; }
        }
        Toast(problem == "" ? $"{done} {(done == 1 ? "ticket" : "tickets")} updated" : $"{done} updated. {problem}", problem != "");
        return LocalRedirect(back);
    }
}
