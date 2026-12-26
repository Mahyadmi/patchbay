namespace Patchbay.Pages.Kb;

public sealed class IndexModel(CurrentUser me, ArticleService articles, SettingsService settings) : AppPage(me)
{
    public string? Q { get; private set; }
    public long? Category { get; private set; }
    public List<Article> Items { get; private set; } = [];
    public List<Category> Categories { get; private set; } = [];

    public void OnGet(string? q, long? category)
    {
        (Q, Category) = (q, category);
        Items = articles.Search(q, category, Me.User);
        Categories = settings.Categories();
    }
}
