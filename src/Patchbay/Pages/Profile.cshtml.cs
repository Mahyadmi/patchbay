using Microsoft.AspNetCore.Mvc;

namespace Patchbay.Pages;

public sealed class ProfileModel(CurrentUser me, UserService users, EmailOptions email) : AppPage(me)
{
    public bool EmailIsOn => email.IsOn;

    public IActionResult OnPostDetails(string? name, string? department, bool emails) => Do(() => users.UpdateProfile(Me.Id, name ?? "", department ?? "", email.IsOn ? emails : Me.User.EmailNotifications), "Profile saved", "/profile");

    public async Task<IActionResult> OnPostPasswordAsync(string? current, string? password, string? again)
    {
        try
        {
            if (!users.PasswordMatches(Me.User, current ?? "")) throw new RuleException("Your current password isn't right.");
            if (password != again) throw new RuleException("The two new passwords don't match.");
            if (password == current) throw new RuleException("Choose a password you aren't using now.");
            users.SetPassword(Me.Id, password ?? "", false, Me.Id);
            // Other devices are signed out. This one gets a fresh cookie.
            await Session.In(HttpContext, users.Find(Me.Id)!, true);
            Toast("Password changed. Your other devices were signed out.");
        }
        catch (RuleException e) { Toast(e.Message, true); }
        return Redirect("/profile");
    }
}
