namespace Patchbay.Pages;

public sealed class ReportsModel(CurrentUser me, ReportService reports) : AppPage(me)
{
    public int Days { get; private set; } = 30;
    public Totals Totals { get; private set; } = new();
    public double? FirstReply { get; private set; }
    public List<DayCount> Daily { get; private set; } = [];
    public List<NameCount> Categories { get; private set; } = [];
    public List<AgentRow> Agents { get; private set; } = [];

    public void OnGet(int days = 30)
    {
        Days = days is 7 or 30 or 90 ? days : 30;
        Totals = reports.Period(Days);
        FirstReply = reports.AverageResponse(Days);
        Daily = reports.Daily(Days);
        Categories = reports.ByCategory(Days);
        Agents = reports.ByAgent(Days);
    }
}
