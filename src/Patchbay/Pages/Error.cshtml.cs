using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Patchbay.Pages;

[IgnoreAntiforgeryToken]
[ResponseCache(NoStore = true)]
public sealed class ErrorModel : PageModel
{
    public string Heading { get; private set; } = "";
    public string Text { get; private set; } = "";

    public void OnGet(int? code) => (Heading, Text) = code switch
    {
        404 => ("Page not found", "This page doesn't exist, or you don't have access to it."),
        400 => ("That didn't go through", "The page was open for too long. Go back, refresh it and try again."),
        413 => ("Those files are too large", "Attach up to 5 files of 10 MB each."),
        429 => ("Too many sign-in attempts", "Wait a minute, then try again."),
        _ => ("Something went wrong", "The problem has been written to the server log. Go back and try again.")
    };

    public void OnPost(int? code) => OnGet(code);
}
