namespace Patchbay.Services;

public sealed class AttachmentStore(Db db, DataPaths paths, TimeProvider clock)
{
    public const long MaxBytes = 10 * 1024 * 1024;
    public const int MaxFiles = 5;

    public static readonly Dictionary<string, string> Types = new(StringComparer.OrdinalIgnoreCase)
    {
        [".png"] = "image/png", [".jpg"] = "image/jpeg", [".jpeg"] = "image/jpeg", [".gif"] = "image/gif", [".webp"] = "image/webp",
        [".pdf"] = "application/pdf", [".txt"] = "text/plain", [".log"] = "text/plain", [".csv"] = "text/csv",
        [".docx"] = "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        [".xlsx"] = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        [".zip"] = "application/zip"
    };

    public static bool IsImage(string fileName) =>
        Types.TryGetValue(Path.GetExtension(fileName), out var type) && type.StartsWith("image/");

    public void Check(IReadOnlyCollection<IFormFile> files)
    {
        if (files.Count > MaxFiles) throw new RuleException($"Attach up to {MaxFiles} files at a time.");
        if (paths.UploadQuota is { } quota && files.Sum(f => f.Length) + Used() > quota)
            throw new RuleException("This demo has room for 10 MB of files. Try a smaller one.");
        foreach (var file in files)
        {
            if (file.Length > MaxBytes) throw new RuleException($"{file.FileName} is larger than 10 MB. Attach a smaller file.");
            if (!Types.ContainsKey(Path.GetExtension(file.FileName)))
                throw new RuleException($"{file.FileName} can't be attached. Use an image, PDF, Word, Excel, text or zip file.");
        }
    }

    private long Used() => Directory.Exists(paths.Uploads) ? new DirectoryInfo(paths.Uploads).GetFiles().Sum(f => f.Length) : 0;

    public async Task Save(long ticketId, long? eventId, IReadOnlyCollection<IFormFile> files)
    {
        Directory.CreateDirectory(paths.Uploads);
        foreach (var file in files.Where(f => f.Length > 0))
        {
            // The name on disk is random, so an uploaded name can never choose a path.
            var stored = Guid.NewGuid().ToString("N");
            await using (var target = File.Create(Path.Combine(paths.Uploads, stored))) await file.CopyToAsync(target);
            db.Insert("""
                INSERT INTO attachments (ticket_id, event_id, file_name, stored_name, size_bytes, created_at)
                VALUES (@ticketId, @eventId, @name, @stored, @size, @now)
                """, new { ticketId, eventId, name = Path.GetFileName(file.FileName), stored, size = file.Length, now = clock.GetUtcNow().UtcDateTime });
        }
    }

    public Attachment? Find(long id) => db.First<Attachment>("""
        SELECT a.*, e.kind AS event_kind FROM attachments a LEFT JOIN ticket_events e ON e.id = a.event_id WHERE a.id = @id
        """, new { id });

    public List<Attachment> For(long ticketId, bool includeNotes) => db.Query<Attachment>("""
        SELECT a.*, e.kind AS event_kind FROM attachments a LEFT JOIN ticket_events e ON e.id = a.event_id
        WHERE a.ticket_id = @ticketId AND (@includeNotes = 1 OR e.kind IS NULL OR e.kind <> 'Note') ORDER BY a.id
        """, new { ticketId, includeNotes });

    public string PathOf(Attachment a) => Path.Combine(paths.Uploads, a.StoredName);
}
