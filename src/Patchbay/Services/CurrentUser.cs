using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace Patchbay.Services;

/// <summary>The signed-in person for this request.</summary>
public sealed class CurrentUser(IHttpContextAccessor http)
{
    internal const string ItemKey = "patchbay-user";

    public User? OrNull => http.HttpContext?.Items[ItemKey] as User;
    public User User => OrNull ?? throw new InvalidOperationException("Nobody is signed in.");
    public long Id => User.Id;
    public bool IsAgent => OrNull?.Role is Role.Agent or Role.Admin;
    public bool IsAdmin => OrNull?.Role is Role.Admin;
}

public static class Session
{
    private const string StampClaim = "stamp";

    public static Task In(HttpContext http, User user, bool remember)
    {
        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Name, user.Name),
            new Claim(ClaimTypes.Role, user.Role.ToString()),
            new Claim(StampClaim, user.SecurityStamp)
        ], CookieAuthenticationDefaults.AuthenticationScheme);
        return http.SignInAsync(new ClaimsPrincipal(identity), new AuthenticationProperties { IsPersistent = remember });
    }

    /// <summary>
    /// Runs on every request. A cookie stops working as soon as the account is disabled,
    /// or its password or role changes, because those all change the security stamp.
    /// </summary>
    public static async Task Validate(CookieValidatePrincipalContext context)
    {
        var id = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
        var user = long.TryParse(id, out var userId)
            ? context.HttpContext.RequestServices.GetRequiredService<UserService>().Find(userId) : null;
        if (user is { IsActive: true } && user.SecurityStamp == context.Principal!.FindFirstValue(StampClaim))
        {
            context.HttpContext.Items[CurrentUser.ItemKey] = user;
            return;
        }
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync();
    }
}
