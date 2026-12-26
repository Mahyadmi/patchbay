using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Patchbay.Pages;

/// <summary>Shared behaviour for every signed-in page.</summary>
public abstract class AppPage(CurrentUser me) : PageModel
{
    public CurrentUser Me { get; } = me;

    protected void Toast(string message, bool isError = false)
    {
        TempData["toast"] = message;
        TempData["toast-error"] = isError;
    }

    /// <summary>
    /// Does the work and then redirects, so refreshing the page never repeats it.
    /// If a rule is broken, the person sees why.
    /// </summary>
    protected IActionResult Do(Action work, string done, string url, string? urlIfRefused = null)
    {
        try { work(); Toast(done); }
        catch (RuleException e) { Toast(e.Message, true); return LocalRedirect(urlIfRefused ?? url); }
        return LocalRedirect(url);
    }
}
