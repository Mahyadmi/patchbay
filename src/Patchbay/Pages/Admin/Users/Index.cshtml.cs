namespace Patchbay.Pages.Admin.Users;

public sealed class IndexModel(CurrentUser me, UserService users) : AppPage(me)
{
    public string? Q { get; private set; }
    public List<User> Items { get; private set; } = [];
    public void OnGet(string? q) => (Q, Items) = (q, users.All(q));
}
