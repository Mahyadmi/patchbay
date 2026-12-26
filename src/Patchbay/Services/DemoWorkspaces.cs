using System.Collections.Concurrent;

namespace Patchbay.Services;

/// <summary>
/// Used only when the app is a public demo. Every visitor works in a private copy of the demo
/// database, so nobody sees what a stranger typed and nobody can spoil it for the next person.
/// Copies are deleted when they have not been used for a while.
/// </summary>
public sealed class DemoWorkspaces(DataPaths root, TimeProvider clock, ILogger<DemoWorkspaces> log) : BackgroundService
{
    public static readonly TimeSpan IdleLimit = TimeSpan.FromHours(2);
    private static readonly TimeSpan TemplateLife = TimeSpan.FromHours(12);
    private const int MaxVisitors = 150;
    private const long UploadQuota = 10 * 1024 * 1024;
    private const string VisitorCookie = "patchbay-visitor";
    internal const string ItemKey = "patchbay-workspace";

    private readonly ConcurrentDictionary<string, DateTimeOffset> _lastUsed = new();
    private readonly Lock _lock = new();
    private DateTimeOffset _templateMade;

    /// <summary>The untouched demo data that new visitors get a copy of.</summary>
    public DataPaths Template => _template ?? throw new InvalidOperationException("The demo data has not been made yet.");
    private DataPaths? _template;

    /// <summary>Makes fresh demo data, so "3 hours ago" stays true on a server that runs for weeks.</summary>
    public void MakeTemplate()
    {
        var next = new DataPaths(Path.Combine(root.Root, "templates", Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(next.Root);
        using (var db = new Db(next))
        {
            Schema.Upgrade(db);
            DemoData.Fill(db);
            db.Query<long>("PRAGMA wal_checkpoint(TRUNCATE)"); // everything into the one file we copy
        }
        var old = _template;
        lock (_lock) (_template, _templateMade) = (next, clock.GetUtcNow());
        if (old is not null) TryDelete(old.Root);
    }

    /// <summary>
    /// Picks the database for this request. A visitor gets a copy the first time they send
    /// something. Anyone only looking at the sign-in page, such as a search engine, reads the template.
    /// </summary>
    public DataPaths For(HttpContext http)
    {
        var signedIn = http.Request.Cookies.ContainsKey("patchbay");
        if (!signedIn && !HttpMethods.IsPost(http.Request.Method)) return Template;

        var id = http.Request.Cookies[VisitorCookie];
        if (id is null || !Guid.TryParseExact(id, "N", out _))
        {
            id = Guid.NewGuid().ToString("N");
            http.Response.Cookies.Append(VisitorCookie, id, new CookieOptions
                { HttpOnly = true, IsEssential = true, SameSite = SameSiteMode.Lax, Secure = http.Request.IsHttps });
        }
        else id = id.ToLowerInvariant();
        return Open(id);
    }

    private DataPaths Open(string id)
    {
        var paths = new DataPaths(Path.Combine(root.Root, "visitors", id)) { UploadQuota = UploadQuota };
        lock (_lock)
        {
            _lastUsed[id] = clock.GetUtcNow();
            if (File.Exists(paths.Database)) return paths;
            while (_lastUsed.Count > MaxVisitors) Remove(_lastUsed.MinBy(v => v.Value).Key);
            Directory.CreateDirectory(paths.Root);
            File.Copy(Template.Database, paths.Database);
        }
        return paths;
    }

    public void RemoveIdle()
    {
        var before = clock.GetUtcNow() - IdleLimit;
        lock (_lock)
            foreach (var (id, used) in _lastUsed)
                if (used < before) Remove(id);
    }

    private void Remove(string id)
    {
        _lastUsed.TryRemove(id, out _);
        TryDelete(Path.Combine(root.Root, "visitors", id));
    }

    private void TryDelete(string folder)
    {
        try { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log.LogWarning("Could not delete {Folder}: {Reason}", folder, e.Message); }
    }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(10));
        try
        {
            while (await timer.WaitForNextTickAsync(stop))
                try
                {
                    RemoveIdle();
                    if (clock.GetUtcNow() - _templateMade > TemplateLife) MakeTemplate();
                }
                catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Demo clean-up failed and will try again."); }
        }
        catch (OperationCanceledException) { /* the app is stopping */ }
    }
}
