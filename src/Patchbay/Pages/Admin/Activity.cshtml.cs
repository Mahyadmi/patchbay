namespace Patchbay.Pages.Admin;

public sealed class ActivityModel(CurrentUser me, AuditService audit) : AppPage(me)
{
    public const int Size = 50;
    public int P { get; private set; } = 1;
    public List<AuditEntry> Items { get; private set; } = [];
    public void OnGet(int p = 1) => (P, Items) = (Math.Max(1, p), audit.Latest(Math.Max(1, p), Size));
}
