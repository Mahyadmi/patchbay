using System.Security.Cryptography;
using Microsoft.AspNetCore.Mvc;

namespace Patchbay.Pages.Admin.Users;

public sealed class EditModel(CurrentUser me, UserService users) : AppPage(me)
{
    public User Person { get; private set; } = new() { IsActive = true };
    /// <summary>Shown once, right after it is created. Only its hash is stored.</summary>
    public string? NewPassword { get; private set; }

    public IActionResult OnGet(long? id)
    {
        if (id is not { } i) return Page();
        if (users.Find(i) is not { } person) return NotFound();
        Person = person;
        return Page();
    }

    public IActionResult OnPost(long? id, string? name, string? email, Role role, string? department, bool active)
    {
        Person = new User { Id = id ?? 0, Name = name ?? "", Email = email ?? "", Role = role, Department = department ?? "", IsActive = active };
        try
        {
            if (id is { } i)
            {
                users.Update(i, Person.Name, Person.Email, role, Person.Department, active, Me.Id);
                Toast("Person saved");
                return Redirect("/admin/users");
            }
            var password = Temporary();
            Person = users.Find(users.Create(Person.Name, Person.Email, role, Person.Department, password, true, Me.Id))!;
            NewPassword = password;
        }
        catch (RuleException e) { ModelState.AddModelError("", e.Message); }
        return Page();
    }

    public IActionResult OnPostReset(long id)
    {
        if (users.Find(id) is not { } person) return NotFound();
        var password = Temporary();
        users.SetPassword(id, password, true, Me.Id);
        (Person, NewPassword) = (person, password);
        return Page();
    }

    // No letters or numbers that look alike, because these get read out over the phone.
    private static string Temporary() => string.Join('-', Enumerable.Range(0, 3).Select(_ => RandomNumberGenerator.GetString("abcdefghjkmnpqrstuvwxyz23456789", 4)));
}
