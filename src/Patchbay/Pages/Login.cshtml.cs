using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Patchbay.Pages;

public sealed class LoginModel(UserService users, CurrentUser me, IConfiguration config) : PageModel
{
    public string Email { get; private set; } = "";
    public bool PublicDemo => config.GetValue<bool>("PublicDemo");
    public bool Demo => PublicDemo || config.GetValue<bool>("Demo");

    public IActionResult OnGet()
    {
        if (me.OrNull is not null) return Redirect("/");
        return users.AnyExist() ? Page() : Redirect("/setup");
    }

    public async Task<IActionResult> OnPostAsync(string? email, string? password, bool remember, string? returnUrl)
    {
        Email = email ?? "";
        var (user, error) = users.CheckLogin(Email, password ?? "");
        if (user is null)
        {
            ModelState.AddModelError("", error!);
            return Page();
        }
        await Session.In(HttpContext, user, remember);
        return Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : Redirect("/");
    }
}
