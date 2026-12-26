using Microsoft.AspNetCore.Mvc;

namespace Patchbay.Pages.Kb;

public sealed class EditModel(CurrentUser me, ArticleService articles, SettingsService settings) : AppPage(me)
{
    public Article Article { get; private set; } = new();
    public List<Category> Categories { get; private set; } = [];

    public IActionResult OnGet(long? id)
    {
        if (id is { } i)
        {
            if (articles.Find(i, Me.User) is not { } article) return NotFound();
            Article = article;
        }
        Categories = settings.Categories(true);
        return Page();
    }

    public IActionResult OnPost(long? id, string? title, string? summary, string? body, long category, Audience audience)
    {
        Article = new Article { Id = id ?? 0, Title = title?.Trim() ?? "", Summary = summary?.Trim() ?? "", Body = body?.Trim() ?? "", CategoryId = category, Audience = audience };
        try
        {
            var saved = articles.Save(Article, Me.Id);
            Toast("Guide saved");
            return Redirect($"/kb/{saved}");
        }
        catch (RuleException e)
        {
            ModelState.AddModelError("", e.Message);
            Categories = settings.Categories(true);
            return Page();
        }
    }

    public IActionResult OnPostDelete(long id)
    {
        articles.Delete(id);
        Toast("Guide deleted");
        return Redirect("/kb");
    }
}
