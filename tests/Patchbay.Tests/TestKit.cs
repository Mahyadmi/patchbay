using System.Reflection;
using Patchbay.Data;
using Patchbay.Domain;
using Patchbay.Services;

namespace Patchbay.Tests;

/// <summary>Marks a method as a test.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class TestAttribute : Attribute;

/// <summary>A tiny test runner, so the tests need no downloaded packages either.</summary>
public static class Runner
{
    public static async Task<int> Main()
    {
        var (passed, failed) = (0, 0);
        foreach (var type in Assembly.GetExecutingAssembly().GetTypes().OrderBy(t => t.Name))
            foreach (var test in type.GetMethods().Where(m => m.GetCustomAttribute<TestAttribute>() is not null))
            {
                var name = $"{type.Name}: {test.Name.Replace('_', ' ')}";
                try
                {
                    var instance = Activator.CreateInstance(type);
                    if (test.Invoke(instance, null) is Task task) await task;
                    (instance as IDisposable)?.Dispose();
                    Console.WriteLine($"  pass  {name}");
                    passed++;
                }
                catch (Exception e)
                {
                    Console.WriteLine($"  FAIL  {name}\n        {(e.InnerException ?? e).Message}");
                    failed++;
                }
            }
        Console.WriteLine($"\n{passed} passed, {failed} failed");
        Environment.Exit(failed == 0 ? 0 : 1);
        return failed;
    }
}

public static class Check
{
    public static void Equal<T>(T expected, T actual, string what = "")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"{what} expected <{expected}> but was <{actual}>".Trim());
    }

    public static void True(bool value, string what) { if (!value) throw new Exception(what); }

    public static void Refused(Action action, string part)
    {
        try { action(); }
        catch (RuleException e) when (e.Message.Contains(part)) { return; }
        catch (RuleException e) { throw new Exception($"Refused for a different reason: {e.Message}"); }
        throw new Exception($"Should have been refused with \"{part}\"");
    }
}

public sealed class TestClock(DateTime now) : TimeProvider
{
    public DateTime Now { get; set; } = now;
    public override DateTimeOffset GetUtcNow() => new(Now, TimeSpan.Zero);
}

/// <summary>A real, empty database in a temporary folder with three people in it.</summary>
public abstract class WithDatabase : IDisposable
{
    protected const string Password = "correct horse battery";
    protected readonly TestClock Clock = new(new DateTime(2026, 3, 4, 10, 0, 0, DateTimeKind.Utc)); // a Wednesday
    protected readonly EmailOptions Email = new();
    protected readonly Db Db;
    protected readonly UserService Users;
    protected readonly SettingsService Settings;
    protected readonly NotificationService Notify;
    protected readonly TicketService Tickets;
    protected readonly AssetService Assets;
    protected readonly ArticleService Articles;
    protected readonly User Admin, Agent, Staff, OtherStaff;
    private readonly DataPaths _paths = new(Directory.CreateTempSubdirectory("patchbay-test").FullName);

    protected WithDatabase()
    {
        Db = new Db(_paths);
        Schema.Upgrade(Db);
        var audit = new AuditService(Db, Clock);
        Users = new UserService(Db, audit, Clock);
        Settings = new SettingsService(Db, audit);
        Notify = new NotificationService(Db, _paths, new LiveUpdates(), Clock, Email);
        Tickets = new TicketService(Db, Settings, Notify, Users, Clock);
        Assets = new AssetService(Db, audit, Clock);
        Articles = new ArticleService(Db, Clock);
        User Add(string name, Role role) => Users.Find(Users.Create(name, $"{name}@test.example", role, "", Password, false))!;
        (Admin, Agent, Staff, OtherStaff) = (Add("Ada", Role.Admin), Add("Alan", Role.Agent), Add("Sam", Role.Staff), Add("Olu", Role.Staff));
    }

    protected long Raise(User? by = null, Level impact = Level.Low, Level urgency = Level.Low, string title = "Printer is broken") =>
        Tickets.Create(new NewTicket(title, "It makes a noise", 1, impact, urgency, (by ?? Staff).Id, null), by ?? Staff);

    protected Ticket Get(long id) => Tickets.Find(id, Admin)!;

    public void Dispose()
    {
        Db.Dispose();
        Directory.Delete(_paths.Root, true);
        GC.SuppressFinalize(this);
    }
}
