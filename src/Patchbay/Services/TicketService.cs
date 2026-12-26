namespace Patchbay.Services;

public sealed record NewTicket(string Title, string Description, long CategoryId, Level Impact, Level Urgency, long RequesterId, long? AssetId);

public sealed class TicketFilter
{
    public string View { get; set; } = "open";
    public string? Q { get; set; }
    public Priority? Priority { get; set; }
    public long? Category { get; set; }
    public long? Assignee { get; set; }
    public string? Tag { get; set; }
    public string Sort { get; set; } = "due";
    public int P { get; set; } = 1;
}

/// <summary>
/// All the rules about tickets live here, not in the pages, so the web pages, the board
/// and the tests go through exactly the same checks.
/// </summary>
public sealed class TicketService(Db db, SettingsService settings, NotificationService notify, UserService users, TimeProvider clock)
{
    public const int PageSize = 25;
    public const int AutoCloseDays = 5;
    private const string Open = "('New','InProgress','Waiting')";

    private const string Select = """
        SELECT t.*, c.name AS category_name, c.icon AS category_icon, r.name AS requester_name,
               a.name AS assignee_name, s.name AS asset_name, s.tag AS asset_tag
        FROM tickets t
        JOIN categories c ON c.id = t.category_id
        JOIN users r ON r.id = t.requester_id
        LEFT JOIN users a ON a.id = t.assignee_id
        LEFT JOIN assets s ON s.id = t.asset_id
        """;

    private DateTime Now => clock.GetUtcNow().UtcDateTime;
    private static bool IsAgent(User u) => u.Role is Role.Agent or Role.Admin;

    // ---------- Reading ----------

    /// <summary>Returns null when the ticket doesn't exist or this person may not see it.</summary>
    public Ticket? Find(long id, User viewer)
    {
        var ticket = db.First<Ticket>(Select + " WHERE t.id = @id", new { id });
        return ticket is not null && (IsAgent(viewer) || ticket.RequesterId == viewer.Id) ? ticket : null;
    }

    public List<TicketEvent> Events(long ticketId, User viewer) => db.Query<TicketEvent>("""
        SELECT e.*, u.name AS user_name, u.role AS user_role FROM ticket_events e LEFT JOIN users u ON u.id = e.user_id
        WHERE e.ticket_id = @ticketId AND (@seeNotes = 1 OR e.kind <> 'Note') ORDER BY e.id
        """, new { ticketId, seeNotes = IsAgent(viewer) });

    public List<string> Tags(long ticketId) => db.Query<string>("SELECT tag FROM ticket_tags WHERE ticket_id = @ticketId ORDER BY tag", new { ticketId });
    public List<string> AllTags() => db.Query<string>("SELECT DISTINCT tag FROM ticket_tags ORDER BY tag LIMIT 200");

    public (List<Ticket> Items, int Total) Search(TicketFilter f, User viewer, int pageSize = PageSize)
    {
        var where = new List<string>();
        var args = new Dictionary<string, object?> { ["me"] = viewer.Id, ["now"] = Now };

        if (!IsAgent(viewer)) where.Add("t.requester_id = @me");
        where.Add(f.View switch
        {
            "mine" => $"t.assignee_id = @me AND t.status IN {Open}",
            "unassigned" => $"t.assignee_id IS NULL AND t.status IN {Open}",
            "overdue" => "t.status IN ('New','InProgress') AND t.due_at < @now",
            "waiting" => "t.status = 'Waiting'",
            "resolved" => "t.status = 'Resolved'",
            "closed" => "t.status = 'Closed'",
            "all" => "1 = 1",
            _ => $"t.status IN {Open}"
        });

        if (!string.IsNullOrWhiteSpace(f.Q))
        {
            var q = f.Q.Trim();
            var number = q.StartsWith("T-", StringComparison.OrdinalIgnoreCase) ? q[2..] : q.TrimStart('#');
            args["id"] = long.TryParse(number, out var id) ? id : -1;
            args["like"] = "%" + q.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            where.Add(@"(t.id = @id OR t.title LIKE @like ESCAPE '\' OR t.description LIKE @like ESCAPE '\' OR r.name LIKE @like ESCAPE '\')");
        }
        if (f.Priority is { } priority) { where.Add("t.priority = @priority"); args["priority"] = priority; }
        if (f.Category is { } category) { where.Add("t.category_id = @category"); args["category"] = category; }
        if (f.Assignee is { } assignee) { where.Add("t.assignee_id = @assignee"); args["assignee"] = assignee; }
        if (!string.IsNullOrWhiteSpace(f.Tag)) { where.Add("t.id IN (SELECT ticket_id FROM ticket_tags WHERE tag = @tag)"); args["tag"] = f.Tag; }

        var filter = " WHERE " + string.Join(" AND ", where);
        const string rank = "CASE t.priority WHEN 'Critical' THEN 0 WHEN 'High' THEN 1 WHEN 'Medium' THEN 2 ELSE 3 END";
        var order = f.Sort switch
        {
            "newest" => "t.id DESC",
            "updated" => "t.updated_at DESC, t.id DESC",
            "priority" => $"{rank}, t.due_at",
            _ => f.View is "resolved" or "closed" or "all" ? "t.updated_at DESC, t.id DESC" : "t.due_at, t.id"
        };

        var total = (int)db.Count("SELECT COUNT(*) FROM tickets t JOIN users r ON r.id = t.requester_id" + filter, args);
        args["take"] = pageSize;
        args["skip"] = (Math.Max(1, f.P) - 1) * pageSize;
        return (db.Query<Ticket>($"{Select}{filter} ORDER BY {order} LIMIT @take OFFSET @skip", args), total);
    }

    // ---------- Creating ----------

    public long Create(NewTicket input, User actor)
    {
        var title = input.Title.Trim();
        var description = input.Description.Trim();
        if (title.Length is 0 or > 150) throw new RuleException("Give the ticket a short title of up to 150 characters.");
        if (description.Length is 0 or > 20_000) throw new RuleException("Describe what's happening.");
        if (settings.Categories().All(c => c.Id != input.CategoryId)) throw new RuleException("Choose a category.");
        if (!Enum.IsDefined(input.Impact) || !Enum.IsDefined(input.Urgency)) throw new RuleException("Choose who is affected and how badly.");

        var requesterId = IsAgent(actor) ? input.RequesterId : actor.Id;
        if (users.Find(requesterId) is not { IsActive: true }) throw new RuleException("Choose who this ticket is for.");
        if (input.AssetId is { } assetId)
        {
            var allowed = db.Count("SELECT COUNT(*) FROM assets WHERE id = @assetId AND (@agent = 1 OR owner_id = @me)",
                new { assetId, agent = IsAgent(actor), me = actor.Id });
            if (allowed == 0) throw new RuleException("Choose equipment from the list.");
        }

        var priority = PriorityRules.From(input.Impact, input.Urgency);
        var target = settings.Target(priority);
        var now = Now;
        return db.Transaction(() =>
        {
            var id = db.Insert("""
                INSERT INTO tickets (title, description, status, impact, urgency, priority, category_id, requester_id, asset_id,
                                     created_at, updated_at, respond_by, due_at)
                VALUES (@title, @description, 'New', @impact, @urgency, @priority, @category, @requesterId, @asset, @now, @now, @respondBy, @due)
                """, new
            {
                title, description, impact = input.Impact, urgency = input.Urgency, priority, category = input.CategoryId, requesterId,
                asset = input.AssetId, now, respondBy = settings.Hours.Add(now, target.ResponseMinutes), due = settings.Hours.Add(now, target.ResolveMinutes)
            });
            AddChange(id, actor.Id, requesterId == actor.Id ? "raised this ticket" : $"raised this ticket for {users.Find(requesterId)!.Name}");
            notify.Send(users.Agents().Select(a => (long?)a.Id).Append(requesterId), actor.Id, $"New {Labels.Of(priority).ToLowerInvariant()} ticket T-{id}: {title}", Url(id));
            return id;
        });
    }

    // ---------- Working on a ticket ----------

    public long Reply(long id, User actor, string body, bool isNote, int minutesSpent = 0)
    {
        body = body.Trim();
        if (body.Length is 0 or > 20_000) throw new RuleException("Write a message first.");
        if (minutesSpent is < 0 or > 1440) throw new RuleException("Time spent must be between 0 and 1440 minutes.");
        var agent = IsAgent(actor);
        if (!agent) (isNote, minutesSpent) = (false, 0);

        return db.Transaction(() =>
        {
            var ticket = Get(id, actor);
            if (ticket.Status == TicketStatus.Closed && !isNote)
                throw new RuleException("This ticket is closed. Raise a new one if the problem is back.");

            var eventId = db.Insert("""
                INSERT INTO ticket_events (ticket_id, user_id, kind, body, minutes_spent, created_at)
                VALUES (@id, @user, @kind, @body, @minutesSpent, @now)
                """, new { id, user = actor.Id, kind = isNote ? EventKind.Note : EventKind.Reply, body, minutesSpent, now = Now });
            db.Execute("UPDATE tickets SET updated_at = @now WHERE id = @id", new { id, now = Now });

            var fromRequester = actor.Id == ticket.RequesterId;
            if (isNote)
                notify.Send([ticket.AssigneeId], actor.Id, $"{actor.Name} added a note to T-{id}", Url(id));
            else
            {
                if (agent && !fromRequester)
                    db.Execute("UPDATE tickets SET responded_at = COALESCE(responded_at, @now) WHERE id = @id", new { id, now = Now });
                notify.Send([ticket.RequesterId, ticket.AssigneeId], actor.Id, $"{actor.Name} replied on T-{id}: {ticket.Title}", Url(id));
                // An answer from the requester puts the ball back in the IT team's court.
                if (fromRequester && ticket.Status is (TicketStatus.Waiting or TicketStatus.Resolved))
                    Move(ticket, TicketStatus.InProgress, actor, null);
            }
            return eventId;
        });
    }

    public void SetStatus(long id, TicketStatus to, User actor, string? resolution = null) => db.Transaction(() =>
    {
        var ticket = Get(id, actor);
        if (ticket.Status == to) return;
        // Staff may only confirm a fix or say it didn't work. Everything else is for the IT team.
        if (!IsAgent(actor) && !(ticket.Status == TicketStatus.Resolved && to is (TicketStatus.Closed or TicketStatus.InProgress)))
            throw new RuleException("Only the IT team can change that.");
        if (!StatusRules.CanMove(ticket.Status, to))
            throw new RuleException($"A ticket can't go from {Labels.Of(ticket.Status).ToLowerInvariant()} to {Labels.Of(to).ToLowerInvariant()}.");
        Move(ticket, to, actor, resolution);
    });

    private void Move(Ticket t, TicketStatus to, User? actor, string? resolution)
    {
        var now = Now;
        var due = t.DueAt;
        if (to == TicketStatus.Resolved && string.IsNullOrWhiteSpace(resolution))
            throw new RuleException("Say how it was fixed before you resolve the ticket.");

        // Time spent waiting for the requester doesn't count against the target.
        if (t.Status == TicketStatus.Waiting && t.WaitingSince is { } since && since < due)
            due = settings.Hours.Add(due, settings.Hours.MinutesBetween(since, now));
        var reopened = t.Status is (TicketStatus.Resolved or TicketStatus.Closed) && to == TicketStatus.InProgress;
        if (reopened)
            due = settings.Hours.Add(now, settings.Target(t.Priority).ResolveMinutes);

        db.Execute("""
            UPDATE tickets SET status = @to, due_at = @due, updated_at = @now,
                waiting_since = CASE WHEN @to = 'Waiting' THEN @now END,
                resolved_at = CASE WHEN @to = 'Resolved' THEN @now WHEN @to = 'Closed' THEN COALESCE(resolved_at, @now) END,
                closed_at = CASE WHEN @to = 'Closed' THEN @now END,
                responded_at = CASE WHEN @to = 'Resolved' THEN COALESCE(responded_at, @now) ELSE responded_at END,
                resolution = CASE WHEN @to = 'Resolved' THEN @resolution WHEN @to = 'Closed' THEN resolution ELSE '' END,
                merged_into_id = CASE WHEN @to = 'Closed' THEN merged_into_id END,
                overdue_alerted = CASE WHEN @due > @now THEN 0 ELSE overdue_alerted END
            WHERE id = @id
            """, new { id = t.Id, to, due, now, resolution = resolution?.Trim() ?? "" });

        AddChange(t.Id, actor?.Id, to switch
        {
            TicketStatus.Resolved => "resolved this ticket",
            TicketStatus.Closed => actor is null ? $"closed automatically after {AutoCloseDays} days" : "closed this ticket",
            _ when reopened => "reopened this ticket",
            _ => $"changed status from {Labels.Of(t.Status)} to {Labels.Of(to)}"
        });
        var text = to switch
        {
            TicketStatus.Resolved => $"T-{t.Id} is resolved. Did it work?",
            TicketStatus.Waiting => $"T-{t.Id} needs an answer from you",
            _ when reopened => $"T-{t.Id} was reopened: {t.Title}",
            _ => $"T-{t.Id} is now {Labels.Of(to).ToLowerInvariant()}"
        };
        notify.Send(to is TicketStatus.Waiting or TicketStatus.Resolved ? [t.RequesterId] : [t.RequesterId, t.AssigneeId], actor?.Id, text, Url(t.Id));
        if (to == TicketStatus.Resolved) TellMerged(t.Id, actor?.Id, resolution!.Trim());
    }

    /// <summary>Passes the fix on to everyone who reported the same problem.</summary>
    private void TellMerged(long mainId, long? actorId, string fix)
    {
        foreach (var t in MergedInto(mainId))
        {
            db.Execute("UPDATE tickets SET resolution = @fix, updated_at = @now WHERE id = @id", new { id = t.Id, fix, now = Now });
            AddChange(t.Id, actorId, "fixed the problem this ticket reported");
            notify.Send([t.RequesterId], actorId, $"The problem you reported in T-{t.Id} is fixed", Url(t.Id));
        }
    }

    public void Assign(long id, long? assigneeId, User actor) => db.Transaction(() =>
    {
        RequireAgent(actor);
        var ticket = Get(id, actor);
        if (ticket.AssigneeId == assigneeId) return;
        var assignee = assigneeId is { } a ? users.Agents().Find(u => u.Id == a) ?? throw new RuleException("Choose someone from the IT team.") : null;
        db.Execute("UPDATE tickets SET assignee_id = @assigneeId, updated_at = @now WHERE id = @id", new { id, assigneeId, now = Now });
        AddChange(id, actor.Id, assignee is null ? "removed the assignee" : assignee.Id == actor.Id ? "took this ticket" : $"assigned this to {assignee.Name}");
        if (assignee is not null)
            notify.Send([assignee.Id], actor.Id, $"{actor.Name} assigned you T-{id}: {ticket.Title}", Url(id));
        if (assignee is not null && ticket.Status == TicketStatus.New) Move(ticket, TicketStatus.InProgress, actor, null);
    });

    public void EditDetails(long id, Level impact, Level urgency, long categoryId, long? assetId, string tags, User actor) => db.Transaction(() =>
    {
        RequireAgent(actor);
        var t = Get(id, actor);
        var category = settings.Categories(true).Find(c => c.Id == categoryId) ?? throw new RuleException("Choose a category.");
        if (assetId is { } a && db.Count("SELECT COUNT(*) FROM assets WHERE id = @a", new { a }) == 0) throw new RuleException("Choose equipment from the list.");

        var priority = PriorityRules.From(impact, urgency);
        var (due, respondBy) = (t.DueAt, t.RespondBy);
        if (priority != t.Priority)
        {
            // Move the deadline by the difference between the two targets, which keeps any paused time.
            var target = settings.Target(priority);
            var paused = Math.Max(0, settings.Hours.MinutesBetween(t.CreatedAt, t.DueAt) - settings.Target(t.Priority).ResolveMinutes);
            due = settings.Hours.Add(t.CreatedAt, target.ResolveMinutes + paused);
            respondBy = settings.Hours.Add(t.CreatedAt, target.ResponseMinutes);
            AddChange(id, actor.Id, $"changed priority from {Labels.Of(t.Priority)} to {Labels.Of(priority)}");
        }
        if (categoryId != t.CategoryId) AddChange(id, actor.Id, $"moved this from {t.CategoryName} to {category.Name}");
        if (assetId != t.AssetId) AddChange(id, actor.Id, assetId is null ? "removed the linked equipment" : "linked equipment");

        db.Execute("""
            UPDATE tickets SET impact = @impact, urgency = @urgency, priority = @priority, category_id = @categoryId, asset_id = @assetId,
                due_at = @due, respond_by = @respondBy, updated_at = @now WHERE id = @id
            """, new { id, impact, urgency, priority, categoryId, assetId, due, respondBy, now = Now });
        db.Execute("DELETE FROM ticket_tags WHERE ticket_id = @id", new { id });
        foreach (var tag in tags.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                     .Select(x => x.ToLowerInvariant()).Where(x => x.Length <= 30).Distinct().Take(10))
            db.Execute("INSERT INTO ticket_tags VALUES (@id, @tag)", new { id, tag });
    });

    /// <summary>
    /// Closes a ticket because it reports the same problem as another one. Its requester is told
    /// when the main ticket is fixed, but never sees that ticket, which may be a colleague's.
    /// </summary>
    public void Merge(long id, long intoId, User actor) => db.Transaction(() =>
    {
        RequireAgent(actor);
        var duplicate = Get(id, actor);
        if (id == intoId) throw new RuleException("Enter the number of a different ticket.");
        var main = Find(intoId, actor) ?? throw new RuleException($"There is no ticket T-{intoId}.");
        if (!duplicate.IsOpen) throw new RuleException("Only an open ticket can be merged.");
        if (!main.IsOpen) throw new RuleException($"T-{intoId} isn't open. Choose the ticket you are still working on.");

        // Anything already merged into this one follows it to the new main ticket.
        db.Execute("UPDATE tickets SET merged_into_id = @intoId WHERE merged_into_id = @id", new { id, intoId });
        db.Execute("""
            UPDATE tickets SET status = 'Closed', merged_into_id = @intoId, resolved_at = @now, closed_at = @now, updated_at = @now, waiting_since = NULL
            WHERE id = @id
            """, new { id, intoId, now = Now });
        AddChange(id, actor.Id, "closed this ticket because the same problem is being fixed in another one");
        // A note, because the main ticket's requester shouldn't learn who else had the problem.
        db.Insert("INSERT INTO ticket_events (ticket_id, user_id, kind, body, created_at) VALUES (@intoId, @user, 'Note', @body, @now)",
            new { intoId, user = actor.Id, body = $"Merged T-{id} from {duplicate.RequesterName} into this ticket.", now = Now });
        notify.Send([duplicate.RequesterId], actor.Id, $"T-{id} is being fixed together with another report. We'll tell you when it's done.", Url(id));
    });

    public List<Ticket> MergedInto(long id) => db.Query<Ticket>(Select + " WHERE t.merged_into_id = @id ORDER BY t.id", new { id });

    public void Rate(long id, int rating, string comment, User actor) => db.Transaction(() =>
    {
        var t = Get(id, actor);
        if (t.RequesterId != actor.Id) throw new RuleException("Only the person who raised the ticket can rate it.");
        if (t.MergedIntoId is not null) throw new RuleException("This ticket was fixed as part of another one, so it can't be rated.");
        if (t.IsOpen) throw new RuleException("You can rate a ticket once it's resolved.");
        if (rating is < 1 or > 5) throw new RuleException("Choose a rating from 1 to 5.");
        db.Execute("UPDATE tickets SET rating = @rating, rating_comment = @comment WHERE id = @id",
            new { id, rating, comment = comment.Trim()[..Math.Min(500, comment.Trim().Length)] });
        AddChange(id, actor.Id, $"rated the help {rating} out of 5");
    });

    // ---------- Housekeeping, run by the background worker ----------

    public void CloseOldResolved()
    {
        var before = Now.AddDays(-AutoCloseDays);
        foreach (var t in db.Query<Ticket>(Select + " WHERE t.status = 'Resolved' AND t.resolved_at < @before", new { before }))
            db.Transaction(() => Move(t, TicketStatus.Closed, null, null));
    }

    public void AlertOverdue()
    {
        foreach (var t in db.Query<Ticket>(Select + " WHERE t.status IN ('New','InProgress') AND t.due_at < @now AND t.overdue_alerted = 0", new { now = Now }))
            db.Transaction(() =>
            {
                db.Execute("UPDATE tickets SET overdue_alerted = 1 WHERE id = @id", new { id = t.Id });
                notify.Send(t.AssigneeId is null ? users.Agents().Select(a => (long?)a.Id) : [t.AssigneeId], null, $"T-{t.Id} is overdue: {t.Title}", Url(t.Id));
            });
    }

    private Ticket Get(long id, User actor) => Find(id, actor) ?? throw new RuleException("That ticket doesn't exist, or you don't have access to it.");
    private static void RequireAgent(User actor) { if (!IsAgent(actor)) throw new RuleException("Only the IT team can change that."); }
    private static string Url(long id) => $"/tickets/{id}";

    private void AddChange(long id, long? userId, string body) => db.Insert(
        "INSERT INTO ticket_events (ticket_id, user_id, kind, body, created_at) VALUES (@id, @userId, 'Change', @body, @now)",
        new { id, userId, body, now = Now });
}
