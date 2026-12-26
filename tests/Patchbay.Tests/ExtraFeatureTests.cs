using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Patchbay.Domain;
using Patchbay.Services;

namespace Patchbay.Tests;

public sealed class MergeTests : WithDatabase
{
    [Test] public void A_duplicate_closes_and_hears_about_the_fix()
    {
        var (main, copy) = (Raise(), Raise(OtherStaff));
        Tickets.Merge(copy, main, Agent);
        Check.Equal(TicketStatus.Closed, Get(copy).Status);
        Check.Equal(main, Get(copy).MergedIntoId);
        Tickets.SetStatus(main, TicketStatus.Resolved, Agent, "New toner");
        Check.Equal("New toner", Get(copy).Resolution);
        Check.True(Notify.Latest(OtherStaff.Id).Any(n => n.Text.Contains("is fixed")), "The second reporter wasn't told");
    }

    [Test] public void Merging_never_shows_a_colleagues_ticket()
    {
        var (main, copy) = (Raise(title: "Private salary problem"), Raise(OtherStaff));
        Tickets.Merge(copy, main, Agent);
        Check.True(Tickets.Find(main, OtherStaff) is null, "The main ticket became visible");
        var seen = string.Join(' ', Tickets.Events(copy, OtherStaff).Select(e => e.Body).Concat(Notify.Latest(OtherStaff.Id).Select(n => n.Text)));
        Check.True(Tickets.Events(main, Staff).All(e => !e.Body.Contains(OtherStaff.Name)), "The first reporter saw a colleague's name");
        Check.True(!seen.Contains("salary") && !seen.Contains($"T-{main}") && !seen.Contains(Staff.Name), seen);
    }

    [Test] public void Bad_merges_are_refused()
    {
        var (a, b) = (Raise(), Raise());
        Check.Refused(() => Tickets.Merge(a, a, Agent), "different ticket");
        Check.Refused(() => Tickets.Merge(a, 999, Agent), "no ticket");
        Check.Refused(() => Tickets.Merge(a, b, Staff), "Only the IT team");
        Tickets.SetStatus(b, TicketStatus.Resolved, Agent, "Done");
        Check.Refused(() => Tickets.Merge(a, b, Agent), "isn't open");
        Check.Refused(() => Tickets.Merge(b, a, Agent), "Only an open ticket");
    }

    [Test] public void Chains_follow_the_main_ticket_and_reopening_unlinks()
    {
        var (a, b, c) = (Raise(), Raise(), Raise());
        Tickets.Merge(a, b, Agent);
        Tickets.Merge(b, c, Agent);
        Check.Equal(c, Get(a).MergedIntoId);
        Tickets.SetStatus(a, TicketStatus.InProgress, Agent);
        Check.True(Get(a).MergedIntoId is null, "A reopened ticket should stand alone");
    }

    [Test] public void Duplicates_are_left_out_of_reports()
    {
        var (main, copy) = (Raise(), Raise());
        Tickets.Merge(copy, main, Agent);
        var totals = new ReportService(Db, Settings, Clock).Period(7);
        Check.Equal(1, totals.Opened);
        Check.Equal(0, totals.Resolved);
    }
}

public sealed class ImportTests : WithDatabase
{
    private ImportResult Import(string csv) => new AssetImport(Db, Assets, Users).Run(csv, Admin.Id);

    [Test] public void Reads_quotes_dates_owners_and_blank_lines()
    {
        var r = Import("\uFEFFTag,Name,Type,Owner,Warranty until,Notes\r\nlap-1,\"Dell, 14 inch\",laptop,sam@test.example,31/12/2028,\"Two\nlines\"\r\n\r\nMON-1,Screen,Monitor,,2027-01-05,\r\n");
        Check.Equal("", string.Join('|', r.Problems));
        Check.Equal(2, r.Added);
        var laptop = Assets.Search(new AssetFilter { Q = "LAP-1" }).Single();
        Check.Equal("Dell, 14 inch", laptop.Name);
        Check.Equal(Staff.Id, laptop.OwnerId);
        Check.Equal(AssetStatus.InUse, laptop.Status);
        Check.Equal(new DateOnly(2028, 12, 31), laptop.WarrantyUntil);
    }

    [Test] public void One_bad_row_stops_everything()
    {
        var r = Import("Tag,Name,Type,Owner,Purchased\nA-1,Good,Laptop,,\nA-2,Bad,Spaceship,Nobody Here,soon");
        Check.Equal(3, r.Problems.Count);
        Check.True(r.Problems.All(p => p.StartsWith("Line 3")), string.Join('|', r.Problems));
        Check.Equal(0, Assets.Search(new AssetFilter()).Count);
        Check.True(Import("Tag,Name,Type\nB-1,One,Laptop\nB-1,Two,Laptop").Problems.Single().Contains("already used"), "Repeated tags");
        Check.Equal(0, Assets.Search(new AssetFilter()).Count);
    }

    [Test] public void Existing_tags_are_left_alone_and_semicolons_work()
    {
        Import("Tag;Name;Type\nA-1;First;Laptop");
        var r = Import("Tag;Name;Type\na-1;Changed;Laptop\nA-2;New;Phone");
        Check.Equal((1, 1), (r.Added, r.AlreadyThere));
        Check.Equal("First", Assets.Search(new AssetFilter { Q = "A-1" }).Single().Name);
    }

    [Test] public void Missing_headings_are_explained() => Check.Refused(() => Import("Name,Type\nx,Laptop"), "\"Tag\"");
}

public sealed class EmailTests : WithDatabase
{
    private EmailOutbox Outbox() => new(Db, Email, Clock, NullLogger<EmailOutbox>.Instance);
    private long Waiting() => Db.Count("SELECT COUNT(*) FROM outbox");
    private void TurnOn(int port) => (Email.Host, Email.Port, Email.UseTls, Email.From, Email.SiteUrl) = ("127.0.0.1", port, false, "helpdesk@test.example", "https://help.test.example/");

    [Test] public void Nothing_is_queued_while_email_is_off()
    {
        Raise();
        Check.Equal(0L, Waiting());
    }

    [Test] public async Task A_reply_is_emailed_with_a_link()
    {
        using var server = new FakeMailServer();
        TurnOn(server.Port);
        var id = Raise();
        Db.Execute("DELETE FROM outbox");
        Tickets.Reply(id, Agent, "Have you tried turning it off and on?", false);
        await Outbox().SendWaiting();
        Check.Equal(0L, Waiting());
        var mail = await server.Received.WaitAsync(TimeSpan.FromSeconds(10));
        Check.True(mail.Contains("RCPT TO:<Sam@test.example>", StringComparison.OrdinalIgnoreCase), mail);
        Check.True(mail.Replace("=\r\n", "").Contains($"https://help.test.example/tickets/{id}"), mail);
    }

    [Test] public void People_can_turn_emails_off()
    {
        TurnOn(1);
        var id = Raise();
        Db.Execute("DELETE FROM outbox");
        Users.UpdateProfile(Staff.Id, "Sam", "", false);
        Tickets.Reply(id, Agent, "Hello", false);
        Check.Equal(0L, Waiting());
    }

    [Test] public async Task A_broken_mail_server_is_retried_then_given_up()
    {
        var port = FreePort();
        TurnOn(port);
        var id = Raise();
        Db.Execute("DELETE FROM outbox");
        Tickets.Reply(id, Agent, "Hello", false);
        await Outbox().SendWaiting();
        Check.Equal(1L, Db.Count("SELECT attempts FROM outbox"));
        await Outbox().SendWaiting(); // too soon, so nothing happens
        Check.Equal(1L, Db.Count("SELECT attempts FROM outbox"));
        for (var i = 0; i < 4; i++) { Clock.Now = Clock.Now.AddHours(1); await Outbox().SendWaiting(); }
        Check.Equal(0L, Waiting());
    }

    private static int FreePort()
    {
        using var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        return ((IPEndPoint)l.LocalEndpoint).Port;
    }

    /// <summary>Speaks just enough SMTP to accept one message.</summary>
    private sealed class FakeMailServer : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        public int Port { get; }
        public Task<string> Received { get; }

        public FakeMailServer()
        {
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            Received = Task.Run(Accept);
        }

        private async Task<string> Accept()
        {
            using var client = await _listener.AcceptTcpClientAsync();
            using var reader = new StreamReader(client.GetStream(), Encoding.ASCII);
            await using var writer = new StreamWriter(client.GetStream(), Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true };
            var (log, inBody) = (new StringBuilder(), false);
            await writer.WriteLineAsync("220 test");
            while (await reader.ReadLineAsync() is { } line)
            {
                log.Append(line).Append("\r\n");
                if (inBody) { if (line == ".") { await writer.WriteLineAsync("250 ok"); return log.ToString(); } continue; }
                inBody = line == "DATA";
                await writer.WriteLineAsync(inBody ? "354 go" : "250 ok");
            }
            return log.ToString();
        }

        public void Dispose() => _listener.Stop();
    }
}
