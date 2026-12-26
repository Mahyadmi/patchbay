using Patchbay.Domain;
using Patchbay.Services;

namespace Patchbay.Tests;

public sealed class TicketTests : WithDatabase
{
    [Test] public void New_ticket_gets_priority_and_deadline()
    {
        var t = Get(Raise(impact: Level.High, urgency: Level.High));
        Check.Equal(Priority.Critical, t.Priority);
        Check.Equal(Clock.Now.AddHours(4), t.DueAt);
        Check.Equal(TicketStatus.New, t.Status);
    }

    [Test] public void Staff_cannot_see_other_peoples_tickets()
    {
        var id = Raise();
        Check.True(Tickets.Find(id, OtherStaff) is null, "Another person's ticket was visible");
        Check.Equal(0, Tickets.Search(new TicketFilter { View = "all" }, OtherStaff).Total);
        Check.Refused(() => Tickets.Reply(id, OtherStaff, "hello", false), "don't have access");
    }

    [Test] public void Staff_never_see_internal_notes()
    {
        var id = Raise();
        Tickets.Reply(id, Agent, "Secret note", true);
        Check.True(Tickets.Events(id, Staff).All(e => e.Kind != EventKind.Note), "A note was visible");
        Check.Equal(0, Notify.Latest(Staff.Id).Count, "notifications");
    }

    [Test] public void Staff_cannot_write_notes_or_raise_for_others()
    {
        var id = Raise();
        Tickets.Reply(id, Staff, "Trying a note", true, 60);
        var e = Tickets.Events(id, Admin).Last();
        Check.Equal(EventKind.Reply, e.Kind);
        Check.Equal(0, e.MinutesSpent);
        var other = Tickets.Create(new NewTicket("x", "y", 1, Level.Low, Level.Low, OtherStaff.Id, null), Staff);
        Check.Equal(Staff.Id, Get(other).RequesterId);
    }

    [Test] public void Staff_cannot_do_agent_work()
    {
        var id = Raise();
        Check.Refused(() => Tickets.Assign(id, Agent.Id, Staff), "Only the IT team");
        Check.Refused(() => Tickets.SetStatus(id, TicketStatus.Resolved, Staff, "done"), "Only the IT team");
        Check.Refused(() => Tickets.EditDetails(id, Level.High, Level.High, 1, null, "", Staff), "Only the IT team");
    }

    [Test] public void Waiting_pauses_the_deadline()
    {
        var id = Raise(impact: Level.High, urgency: Level.High); // due 14:00
        Tickets.Assign(id, Agent.Id, Agent);
        Tickets.SetStatus(id, TicketStatus.Waiting, Agent);
        Clock.Now = Clock.Now.AddHours(3);
        Tickets.Reply(id, Staff, "Here is the answer", false);
        var t = Get(id);
        Check.Equal(TicketStatus.InProgress, t.Status);
        Check.Equal(new DateTime(2026, 3, 4, 17, 0, 0, DateTimeKind.Utc), t.DueAt);
    }

    [Test] public void Waiting_does_not_rescue_a_late_ticket()
    {
        var id = Raise(impact: Level.High, urgency: Level.High);
        var due = Get(id).DueAt;
        Clock.Now = due.AddHours(1);
        Tickets.SetStatus(id, TicketStatus.Waiting, Agent);
        Clock.Now = Clock.Now.AddHours(1);
        Tickets.SetStatus(id, TicketStatus.InProgress, Agent);
        Check.Equal(due, Get(id).DueAt);
    }

    [Test] public void Changing_priority_moves_the_deadline()
    {
        var id = Raise();
        Tickets.EditDetails(id, Level.High, Level.High, 2, null, "VPN, vpn , printer", Agent);
        var t = Get(id);
        Check.Equal(Priority.Critical, t.Priority);
        Check.Equal(t.CreatedAt.AddHours(4), t.DueAt);
        Check.Equal("printer|vpn", string.Join('|', Tickets.Tags(id)));
    }

    [Test] public void Resolving_needs_an_explanation_and_can_be_reopened()
    {
        var id = Raise();
        Check.Refused(() => Tickets.SetStatus(id, TicketStatus.Resolved, Agent, " "), "how it was fixed");
        Tickets.SetStatus(id, TicketStatus.Resolved, Agent, "New toner");
        Check.True(Get(id).RespondedAt is not null, "A fix counts as a response");
        Clock.Now = Clock.Now.AddDays(1);
        Tickets.SetStatus(id, TicketStatus.InProgress, Staff);
        var t = Get(id);
        Check.True(t.ResolvedAt is null && t.Resolution == "" && t.DueAt > Clock.Now, "Reopening should clear the fix and give a new deadline");
    }

    [Test] public void Closed_tickets_take_no_replies()
    {
        var id = Raise();
        Tickets.SetStatus(id, TicketStatus.Resolved, Agent, "Fixed");
        Tickets.SetStatus(id, TicketStatus.Closed, Staff);
        Check.Refused(() => Tickets.Reply(id, Staff, "One more thing", false), "closed");
    }

    [Test] public void Impossible_moves_are_refused()
    {
        var id = Raise();
        Check.Refused(() => Tickets.SetStatus(id, TicketStatus.Closed, Agent), "can't go from new to closed");
        Tickets.SetStatus(id, TicketStatus.InProgress, Agent);
        Check.Refused(() => Tickets.SetStatus(id, TicketStatus.New, Agent), "can't go");
    }

    [Test] public void Only_the_requester_rates_and_only_when_fixed()
    {
        var id = Raise();
        Check.Refused(() => Tickets.Rate(id, 5, "", Staff), "once it's resolved");
        Tickets.SetStatus(id, TicketStatus.Resolved, Agent, "Fixed");
        Check.Refused(() => Tickets.Rate(id, 5, "", Agent), "Only the person");
        Check.Refused(() => Tickets.Rate(id, 9, "", Staff), "1 to 5");
        Tickets.Rate(id, 4, "Thanks", Staff);
        Check.Equal(4, Get(id).Rating);
    }

    [Test] public void Search_handles_numbers_symbols_and_quotes()
    {
        var id = Raise(title: "100% broken 'quote'");
        Raise(title: "Something else");
        int Hits(string q) => Tickets.Search(new TicketFilter { Q = q, View = "all" }, Admin).Total;
        Check.Equal(1, Hits($"T-{id}"));
        Check.Equal(1, Hits("100%"));
        Check.Equal(1, Hits("'quote'"));
        Check.Equal(0, Hits("%%"));
        Check.Equal(0, Hits("'; DROP TABLE tickets; --"));
        Check.Equal(2, Hits(""));
    }

    [Test] public void Overdue_alert_is_sent_once()
    {
        var id = Raise(impact: Level.High, urgency: Level.High);
        Tickets.Assign(id, Agent.Id, Admin);
        Clock.Now = Clock.Now.AddHours(5);
        Tickets.AlertOverdue();
        Tickets.AlertOverdue();
        Check.Equal(1, Notify.Latest(Agent.Id).Count(n => n.Text.Contains("overdue")));
        Check.Equal(1, Tickets.Search(new TicketFilter { View = "overdue" }, Agent).Total);
    }

    [Test] public void Resolved_tickets_close_after_five_days()
    {
        var id = Raise();
        Tickets.SetStatus(id, TicketStatus.Resolved, Agent, "Fixed");
        Clock.Now = Clock.Now.AddDays(4);
        Tickets.CloseOldResolved();
        Check.Equal(TicketStatus.Resolved, Get(id).Status);
        Clock.Now = Clock.Now.AddDays(2);
        Tickets.CloseOldResolved();
        Check.Equal(TicketStatus.Closed, Get(id).Status);
        Check.Equal("Fixed", Get(id).Resolution);
    }

    [Test] public void Failed_work_is_undone_completely()
    {
        var id = Raise();
        try { Db.Transaction(() => { Tickets.Assign(id, Agent.Id, Admin); throw new Exception("boom"); }); } catch (Exception e) when (e.Message == "boom") { }
        Check.True(Get(id).AssigneeId is null, "Half-finished work was kept");
    }
}

public sealed class UserTests : WithDatabase
{
    [Test] public void Passwords_are_hashed()
    {
        Check.True(!Staff.PasswordHash.Contains(Password), "Password stored as text");
        Check.True(Users.CheckLogin("SAM@test.example ", Password).User is not null, "Email should ignore case and spaces");
    }

    [Test] public void Five_wrong_passwords_lock_the_account()
    {
        for (var i = 0; i < 5; i++) Check.True(Users.CheckLogin(Staff.Email, "wrong").User is null, "Wrong password worked");
        Check.True(Users.CheckLogin(Staff.Email, Password).User is null, "Account should be locked");
        Clock.Now = Clock.Now.AddMinutes(16);
        Check.True(Users.CheckLogin(Staff.Email, Password).User is not null, "Lock should end after 15 minutes");
    }

    [Test] public void Login_never_reveals_which_emails_exist() =>
        Check.Equal(Users.CheckLogin("nobody@test.example", "x").Error, Users.CheckLogin(Staff.Email, "x").Error);

    [Test] public void The_last_admin_is_protected()
    {
        Check.Refused(() => Users.Update(Admin.Id, "Ada", Admin.Email, Role.Staff, "", true, Admin.Id), "only active admin");
        Check.Refused(() => Users.Update(Admin.Id, "Ada", Admin.Email, Role.Admin, "", false, Admin.Id), "only active admin");
    }

    [Test] public void Leaving_the_team_releases_tickets_and_sessions()
    {
        var id = Raise();
        Tickets.Assign(id, Agent.Id, Agent);
        Users.Update(Agent.Id, "Alan", Agent.Email, Role.Agent, "", false, Admin.Id);
        Check.True(Get(id).AssigneeId is null, "Ticket still belongs to someone who left");
        Check.True(Users.Find(Agent.Id)!.SecurityStamp != Agent.SecurityStamp, "Old sessions still work");
        Check.True(Users.CheckLogin(Agent.Email, Password).User is null, "Disabled person could sign in");
    }

    [Test] public void Bad_details_are_refused()
    {
        Check.Refused(() => Users.Create("X", "sam@TEST.example", Role.Staff, "", Password, false), "already uses");
        Check.Refused(() => Users.Create("X", "not-an-email", Role.Staff, "", Password, false), "full email");
        Check.Refused(() => Users.Create("X", "x@test.example", Role.Staff, "", "short", false), "at least 10");
    }
}

public sealed class OtherServiceTests : WithDatabase
{
    [Test] public void Asset_rules()
    {
        Asset New(string tag) => new() { Tag = tag, Name = "Laptop", Kind = AssetKind.Laptop, Status = AssetStatus.InUse, OwnerId = Staff.Id, WarrantyUntil = new DateOnly(2026, 4, 1) };
        var id = Assets.Save(New("lap-1"), Admin.Id);
        Check.Equal("LAP-1", Assets.Find(id)!.Tag);
        Check.Equal(new DateOnly(2026, 4, 1), Assets.Find(id)!.WarrantyUntil);
        Check.Refused(() => Assets.Save(New("LAP-1"), Admin.Id), "already used");
        Check.Equal(1, Assets.Search(new AssetFilter { Expiring = true }).Count);
        Check.Refused(() => Tickets.Create(new NewTicket("x", "y", 1, Level.Low, Level.Low, 0, id), OtherStaff), "from the list");
    }

    [Test] public void Team_only_guides_are_hidden_from_staff()
    {
        var id = Articles.Save(new Article { Title = "Router password", Summary = "s", Body = "b", CategoryId = 1, Audience = Audience.ItTeam }, Admin.Id);
        Check.True(Articles.Find(id, Staff) is null, "Staff could open it");
        Check.Equal(0, Articles.Search("router", null, Staff).Count);
        Check.Equal(1, Articles.Search("router", null, Agent).Count);
    }

    [Test] public void Settings_are_checked_and_used()
    {
        Check.Refused(() => Settings.SaveGeneral("X", new TimeOnly(18, 0), new TimeOnly(8, 0), [1], Admin.Id), "later than");
        Check.Refused(() => Settings.SaveGeneral("X", new TimeOnly(8, 0), new TimeOnly(18, 0), [], Admin.Id), "at least one");
        Settings.SaveTarget(Priority.Low, 30, 60, Admin.Id);
        Check.Equal(Clock.Now.AddHours(1), Get(Raise()).DueAt);
    }
}
