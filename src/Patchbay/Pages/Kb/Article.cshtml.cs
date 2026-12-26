using Microsoft.AspNetCore.Mvc;

namespace Patchbay.Pages.Kb;

public sealed class ArticleModel(CurrentUser me, ArticleService articles) : AppPage(me)
{
    public Article Article { get; private set; } = null!;

    public IActionResult OnGet(long id)
    {
        if (articles.Find(id, Me.User) is not { } article) return NotFound();
        Article = article;
        articles.CountView(id);
        return Page();
    }

    public IActionResult OnPostVote(long id, bool helpful) => Do(() => articles.Vote(id, helpful, Me.User), "Thanks for telling us", $"/kb/{id}");
}
