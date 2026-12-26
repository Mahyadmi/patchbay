using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Patchbay.Pages;

/// <summary>Only works while there are no users at all.</summary>
public sealed class SetupModel(Db db, UserService users, SettingsService settings) : PageModel
{
    public IActionResult OnGet() => users.AnyExist() ? Redirect("/login") : Page();

    public async Task<IActionResult> OnPostAsync(string company, string name, string email, string password)
    {
        try
        {
            var id = db.Transaction(() =>
            {
                if (users.AnyExist()) return 0;
                var admin = users.Create(name ?? "", email ?? "", Role.Admin, "IT", password ?? "", false);
                settings.SaveGeneral(company ?? "", settings.Hours.Start, settings.Hours.End, settings.Hours.Days.Select(d => (int)d).ToArray(), admin);
                return admin;
            });
            if (id != 0) await Session.In(HttpContext, users.Find(id)!, true);
            return Redirect("/");
        }
        catch (RuleException e)
        {
            ModelState.AddModelError("", e.Message);
            return Page();
        }
    }
}
