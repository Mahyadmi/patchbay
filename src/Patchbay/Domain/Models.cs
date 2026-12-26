namespace Patchbay.Domain;

public enum Role { Staff, Agent, Admin }
public enum TicketStatus { New, InProgress, Waiting, Resolved, Closed }
public enum Level { Low, Medium, High }
public enum Priority { Low, Medium, High, Critical }
public enum EventKind { Reply, Note, Change }
public enum AssetKind { Laptop, Desktop, Monitor, Phone, Printer, Network, Server, Accessory }
public enum AssetStatus { InUse, InStock, InRepair, Retired }
public enum Audience { Everyone, ItTeam }

public sealed class User
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public Role Role { get; set; }
    public string Department { get; set; } = "";
    public bool IsActive { get; set; }
    public bool MustChangePassword { get; set; }
    public bool EmailNotifications { get; set; }
    public string SecurityStamp { get; set; } = "";
    public int FailedLogins { get; set; }
    public DateTime? LockedUntil { get; set; }
    public DateTime? LastLoginAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public int OpenTickets { get; set; }
}

public sealed class Category
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string Icon { get; set; } = "";
    public string Hint { get; set; } = "";
    public bool IsActive { get; set; }
}

public sealed class SlaTarget
{
    public Priority Priority { get; set; }
    public int ResponseMinutes { get; set; }
    public int ResolveMinutes { get; set; }
}

public sealed class Ticket
{
    public long Id { get; set; }
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public TicketStatus Status { get; set; }
    public Level Impact { get; set; }
    public Level Urgency { get; set; }
    public Priority Priority { get; set; }
    public long CategoryId { get; set; }
    public long RequesterId { get; set; }
    public long? AssigneeId { get; set; }
    public long? AssetId { get; set; }
    /// <summary>Set when this ticket reports the same problem as another one.</summary>
    public long? MergedIntoId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public DateTime RespondBy { get; set; }
    public DateTime? RespondedAt { get; set; }
    public DateTime DueAt { get; set; }
    public DateTime? WaitingSince { get; set; }
    public DateTime? ResolvedAt { get; set; }
    public DateTime? ClosedAt { get; set; }
    public string Resolution { get; set; } = "";
    public int? Rating { get; set; }
    public string RatingComment { get; set; } = "";

    // Filled by joins, for display
    public string CategoryName { get; set; } = "";
    public string CategoryIcon { get; set; } = "";
    public string RequesterName { get; set; } = "";
    public string? AssigneeName { get; set; }
    public string? AssetName { get; set; }
    public string? AssetTag { get; set; }

    public string Ref => $"T-{Id}";
    public bool IsOpen => Status is TicketStatus.New or TicketStatus.InProgress or TicketStatus.Waiting;
    public SlaState Sla(DateTime now) => SlaRules.StateOf(this, now);
}

public sealed class TicketEvent
{
    public long Id { get; set; }
    public long TicketId { get; set; }
    public long? UserId { get; set; }
    public string? UserName { get; set; }
    public Role? UserRole { get; set; }
    public EventKind Kind { get; set; }
    public string Body { get; set; } = "";
    public int MinutesSpent { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class Attachment
{
    public long Id { get; set; }
    public long TicketId { get; set; }
    public long? EventId { get; set; }
    public string FileName { get; set; } = "";
    public string StoredName { get; set; } = "";
    public long SizeBytes { get; set; }
    public EventKind? EventKind { get; set; }
}

public sealed class Asset
{
    public long Id { get; set; }
    public string Tag { get; set; } = "";
    public string Name { get; set; } = "";
    public AssetKind Kind { get; set; }
    public AssetStatus Status { get; set; }
    public string Serial { get; set; } = "";
    public string Location { get; set; } = "";
    public long? OwnerId { get; set; }
    public string? OwnerName { get; set; }
    public DateOnly? PurchasedOn { get; set; }
    public DateOnly? WarrantyUntil { get; set; }
    public string Notes { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public int OpenTickets { get; set; }
}

public sealed class Article
{
    public long Id { get; set; }
    public string Title { get; set; } = "";
    public string Summary { get; set; } = "";
    public string Body { get; set; } = "";
    public long CategoryId { get; set; }
    public string CategoryName { get; set; } = "";
    public string CategoryIcon { get; set; } = "";
    public Audience Audience { get; set; }
    public long AuthorId { get; set; }
    public string AuthorName { get; set; } = "";
    public int Views { get; set; }
    public int Helpful { get; set; }
    public int NotHelpful { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class CannedReply
{
    public long Id { get; set; }
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
}

public sealed class Notification
{
    public long Id { get; set; }
    public string Text { get; set; } = "";
    public string Url { get; set; } = "";
    public bool IsRead { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class AuditEntry
{
    public string? UserName { get; set; }
    public string Action { get; set; } = "";
    public string Detail { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}
