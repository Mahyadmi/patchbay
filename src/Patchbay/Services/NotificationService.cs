using System.Collections.Concurrent;
using System.Threading.Channels;

namespace Patchbay.Services;

/// <summary>Keeps track of open browser tabs so messages can be pushed to them instantly.</summary>
public sealed class LiveUpdates
{
    private readonly ConcurrentDictionary<Guid, (string Workspace, long UserId, Channel<string> Channel)> _tabs = new();

    public (Guid Id, ChannelReader<string> Reader) Connect(DataPaths workspace, long userId)
    {
        var id = Guid.NewGuid();
        var channel = Channel.CreateBounded<string>(new BoundedChannelOptions(20) { FullMode = BoundedChannelFullMode.DropOldest });
        _tabs[id] = (workspace.Root, userId, channel);
        return (id, channel.Reader);
    }

    public void Disconnect(Guid id) => _tabs.TryRemove(id, out _);

    public void Push(DataPaths workspace, long userId, string text)
    {
        foreach (var tab in _tabs.Values.Where(t => t.UserId == userId && t.Workspace == workspace.Root)) tab.Channel.Writer.TryWrite(text);
    }
}

public sealed class NotificationService(Db db, DataPaths workspace, LiveUpdates live, TimeProvider clock)
{
    public void Send(IEnumerable<long?> to, long? except, string text, string url)
    {
        foreach (var userId in to.OfType<long>().Distinct().Where(id => id != except))
        {
            db.Insert("INSERT INTO notifications (user_id, text, url, created_at) VALUES (@userId, @text, @url, @now)",
                new { userId, text, url, now = clock.GetUtcNow().UtcDateTime });
            live.Push(workspace, userId, text);
        }
    }

    public int Unread(long userId) => (int)db.Count("SELECT COUNT(*) FROM notifications WHERE user_id = @userId AND is_read = 0", new { userId });

    public List<Notification> Latest(long userId, int limit = 50) =>
        db.Query<Notification>("SELECT * FROM notifications WHERE user_id = @userId ORDER BY id DESC LIMIT @limit", new { userId, limit });

    public void MarkRead(long userId, long? id = null) =>
        db.Execute("UPDATE notifications SET is_read = 1 WHERE user_id = @userId AND (@id IS NULL OR id = @id)", new { userId, id });

    public void MarkReadByUrl(long userId, string url) =>
        db.Execute("UPDATE notifications SET is_read = 1 WHERE user_id = @userId AND url = @url AND is_read = 0", new { userId, url });
}
