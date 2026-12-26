using System.Net.Mail;
using Microsoft.AspNetCore.Identity;

namespace Patchbay.Services;

public sealed class UserService(Db db, AuditService audit, TimeProvider clock)
{
    public const int MaxFailedLogins = 5;
    public static readonly TimeSpan LockoutTime = TimeSpan.FromMinutes(15);
    public const int MinPasswordLength = 10;

    private static readonly PasswordHasher<User> Hasher = new();
    // Checked when the email is unknown, so both cases take the same time.
    private static readonly string DummyHash = Hasher.HashPassword(new User(), Guid.NewGuid().ToString());

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public User? Find(long id) => db.First<User>("SELECT * FROM users WHERE id = @id", new { id });
    public bool AnyExist() => db.Count("SELECT COUNT(*) FROM users") > 0;

    public List<User> All(string? q = null) => db.Query<User>("""
        SELECT u.*, (SELECT COUNT(*) FROM tickets t WHERE t.assignee_id = u.id AND t.status IN ('New','InProgress','Waiting')) AS open_tickets
        FROM users u
        WHERE @q = '' OR u.name LIKE @like OR u.email LIKE @like OR u.department LIKE @like
        ORDER BY u.is_active DESC, u.name
        """, new { q = q ?? "", like = $"%{q}%" });

    public List<User> Active() => db.Query<User>("SELECT * FROM users WHERE is_active = 1 ORDER BY name");
    public List<User> Agents() => db.Query<User>("SELECT * FROM users WHERE is_active = 1 AND role IN ('Agent','Admin') ORDER BY name");

    /// <summary>Returns the user, or null with a message that never reveals whether the email exists.</summary>
    public (User? User, string? Error) CheckLogin(string email, string password)
    {
        const string wrong = "That email and password don't match. Check both and try again.";
        var user = db.First<User>("SELECT * FROM users WHERE email = @email", new { email = email.Trim() });
        if (user is null)
        {
            Hasher.VerifyHashedPassword(new User(), DummyHash, password);
            return (null, wrong);
        }
        if (user.LockedUntil > Now)
        {
            Hasher.VerifyHashedPassword(user, DummyHash, password);
            return (null, wrong);
        }
        if (!user.IsActive || Hasher.VerifyHashedPassword(user, user.PasswordHash, password) == PasswordVerificationResult.Failed)
        {
            var failed = user.FailedLogins + 1;
            var lockNow = failed >= MaxFailedLogins;
            db.Execute("UPDATE users SET failed_logins = @failed, locked_until = @until WHERE id = @id",
                new { id = user.Id, failed = lockNow ? 0 : failed, until = lockNow ? Now + LockoutTime : (DateTime?)null });
            if (lockNow) audit.Log("Account locked", $"{user.Name} after {MaxFailedLogins} failed sign-ins", user.Id);
            return (null, wrong);
        }
        db.Execute("UPDATE users SET failed_logins = 0, locked_until = NULL, last_login_at = @now WHERE id = @id",
            new { id = user.Id, now = Now });
        return (user, null);
    }

    public long Create(string name, string email, Role role, string department, string password, bool mustChange, long? by = null)
    {
        (name, email) = Clean(name, email, null);
        CheckPassword(password);
        var id = db.Insert("""
            INSERT INTO users (name, email, password_hash, role, department, must_change_password, security_stamp, created_at)
            VALUES (@name, @email, @hash, @role, @department, @mustChange, @stamp, @now)
            """, new { name, email, hash = Hasher.HashPassword(new User(), password), role, department = department.Trim(), mustChange, stamp = NewStamp(), now = Now });
        audit.Log("User created", $"{name} ({role})", by);
        return id;
    }

    public void Update(long id, string name, string email, Role role, string department, bool active, long by)
    {
        var user = Find(id) ?? throw new RuleException("That user no longer exists.");
        (name, email) = Clean(name, email, id);
        db.Transaction(() =>
        {
            var losesAdmin = user is { Role: Role.Admin, IsActive: true } && (role != Role.Admin || !active);
            if (losesAdmin && db.Count("SELECT COUNT(*) FROM users WHERE role = 'Admin' AND is_active = 1") <= 1)
                throw new RuleException("This is the only active admin. Make someone else an admin first.");

            var stamp = role != user.Role || active != user.IsActive ? NewStamp() : user.SecurityStamp;
            db.Execute("""
                UPDATE users SET name = @name, email = @email, role = @role, department = @department, is_active = @active, security_stamp = @stamp
                WHERE id = @id
                """, new { id, name, email, role, department = department.Trim(), active, stamp });
            // Someone who leaves the IT team can't keep open work.
            if (!active || role == Role.Staff)
                db.Execute("UPDATE tickets SET assignee_id = NULL WHERE assignee_id = @id AND status IN ('New','InProgress','Waiting')", new { id });
            audit.Log("User updated", $"{name}: {role}, {(active ? "active" : "disabled")}", by);
        });
    }

    public void SetPassword(long id, string password, bool mustChange, long by)
    {
        CheckPassword(password);
        db.Execute("""
            UPDATE users SET password_hash = @hash, must_change_password = @mustChange, security_stamp = @stamp, failed_logins = 0, locked_until = NULL
            WHERE id = @id
            """, new { id, hash = Hasher.HashPassword(new User(), password), mustChange, stamp = NewStamp() });
        audit.Log(id == by ? "Password changed" : "Password reset", Find(id)!.Name, by);
    }

    public bool PasswordMatches(User user, string password) =>
        Hasher.VerifyHashedPassword(user, user.PasswordHash, password) != PasswordVerificationResult.Failed;

    public void UpdateProfile(long id, string name, string department, bool emails)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new RuleException("Enter your name.");
        db.Execute("UPDATE users SET name = @name, department = @department, email_notifications = @emails WHERE id = @id",
            new { id, name = name.Trim(), department = department.Trim(), emails });
    }

    private static string NewStamp() => Guid.NewGuid().ToString("N");

    private static void CheckPassword(string password)
    {
        if (password.Length < MinPasswordLength)
            throw new RuleException($"Use a password with at least {MinPasswordLength} characters.");
    }

    private (string, string) Clean(string name, string email, long? self)
    {
        name = name.Trim();
        email = email.Trim();
        if (name.Length is 0 or > 100) throw new RuleException("Enter a name of up to 100 characters.");
        if (!MailAddress.TryCreate(email, out var parsed) || parsed.Address != email)
            throw new RuleException("Enter a full email address, like sam@company.com.");
        if (db.Count("SELECT COUNT(*) FROM users WHERE email = @email AND id <> @self", new { email, self = self ?? 0 }) > 0)
            throw new RuleException("Someone already uses that email address.");
        return (name, email);
    }
}

public sealed class AuditService(Db db, TimeProvider clock)
{
    public void Log(string action, string detail, long? userId) =>
        db.Execute("INSERT INTO audit_log (user_id, action, detail, created_at) VALUES (@userId, @action, @detail, @now)",
            new { userId, action, detail, now = clock.GetUtcNow().UtcDateTime });

    public List<AuditEntry> Latest(int page, int size) => db.Query<AuditEntry>("""
        SELECT a.*, u.name AS user_name FROM audit_log a LEFT JOIN users u ON u.id = a.user_id
        ORDER BY a.id DESC LIMIT @size OFFSET @skip
        """, new { size, skip = (page - 1) * size });
}
