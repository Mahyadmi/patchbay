namespace Patchbay.Services;

public sealed class AssetFilter
{
    public string? Q { get; set; }
    public AssetKind? Kind { get; set; }
    public AssetStatus? Status { get; set; }
    public bool Expiring { get; set; }
}

public sealed class AssetService(Db db, AuditService audit, TimeProvider clock)
{
    private const string Select = """
        SELECT s.*, u.name AS owner_name,
            (SELECT COUNT(*) FROM tickets t WHERE t.asset_id = s.id AND t.status IN ('New','InProgress','Waiting')) AS open_tickets
        FROM assets s LEFT JOIN users u ON u.id = s.owner_id
        """;

    private DateOnly Today => DateOnly.FromDateTime(clock.GetLocalNow().DateTime);

    public Asset? Find(long id) => db.First<Asset>(Select + " WHERE s.id = @id", new { id });
    public List<Asset> OwnedBy(long userId) => db.Query<Asset>(Select + " WHERE s.owner_id = @userId AND s.status <> 'Retired' ORDER BY s.name", new { userId });

    public List<Asset> Search(AssetFilter f) => db.Query<Asset>(Select + """
         WHERE (@q = '' OR s.tag LIKE @like OR s.name LIKE @like OR s.serial LIKE @like OR s.location LIKE @like OR u.name LIKE @like)
           AND (@kind IS NULL OR s.kind = @kind) AND (@status IS NULL OR s.status = @status)
           AND (@expiring = 0 OR (s.status <> 'Retired' AND s.warranty_until BETWEEN @today AND @soon))
         ORDER BY s.tag
        """, new { q = f.Q ?? "", like = $"%{f.Q}%", kind = f.Kind, status = f.Status, expiring = f.Expiring, today = Today, soon = Today.AddDays(90) });

    public long Save(Asset a, long by)
    {
        a.Tag = a.Tag.Trim().ToUpperInvariant();
        a.Name = a.Name.Trim();
        if (a.Tag.Length is 0 or > 30) throw new RuleException("Enter the asset tag, like LAP-0042.");
        if (a.Name.Length is 0 or > 100) throw new RuleException("Enter a name, like Dell Latitude 5450.");
        if (db.Count("SELECT COUNT(*) FROM assets WHERE tag = @Tag AND id <> @Id", a) > 0) throw new RuleException($"{a.Tag} is already used by another item.");
        if (a is { PurchasedOn: { } bought, WarrantyUntil: { } until } && until < bought) throw new RuleException("The warranty can't end before the purchase date.");
        if (a.Status != AssetStatus.InUse && a.OwnerId is not null && a.Status != AssetStatus.InRepair)
            throw new RuleException("Only equipment that is in use or in repair can belong to someone. Clear the owner first.");
        a.CreatedAt = clock.GetUtcNow().UtcDateTime;

        if (a.Id == 0)
        {
            a.Id = db.Insert("""
                INSERT INTO assets (tag, name, kind, status, serial, location, owner_id, purchased_on, warranty_until, notes, created_at)
                VALUES (@Tag, @Name, @Kind, @Status, @Serial, @Location, @OwnerId, @PurchasedOn, @WarrantyUntil, @Notes, @CreatedAt)
                """, a);
            audit.Log("Equipment added", $"{a.Tag} {a.Name}", by);
        }
        else
        {
            db.Execute("""
                UPDATE assets SET tag = @Tag, name = @Name, kind = @Kind, status = @Status, serial = @Serial, location = @Location,
                    owner_id = @OwnerId, purchased_on = @PurchasedOn, warranty_until = @WarrantyUntil, notes = @Notes WHERE id = @Id
                """, a);
            audit.Log("Equipment updated", $"{a.Tag} {a.Name}", by);
        }
        return a.Id;
    }

    public List<Ticket> History(long assetId) => db.Query<Ticket>("""
        SELECT t.*, r.name AS requester_name FROM tickets t JOIN users r ON r.id = t.requester_id
        WHERE t.asset_id = @assetId ORDER BY t.id DESC LIMIT 50
        """, new { assetId });
}
