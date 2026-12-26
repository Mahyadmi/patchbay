using System.Net;
using System.Text.RegularExpressions;
using Patchbay.Data;

namespace Patchbay.Tests;

/// <summary>Starts the real app with demo data and uses it over HTTP, like a browser does.</summary>
public sealed class WebTests
{
    private const string Url = "http://127.0.0.1:5099";
    private const string AutomationToken = "test-token-0123456789-0123456789-abc";
    private static Task? _app;

    private static async Task Start()
    {
        if (_app is not null) return;
        var data = Directory.CreateTempSubdirectory("patchbay-web").FullName;
        var root = FindRoot();
        _app = Task.Run(() => typeof(Program).Assembly.EntryPoint!.Invoke(null,
            [new[] { "--Urls", Url, "--DataPath", data, "--OpenBrowser", "false", "--Demo", "true", "--contentRoot", root, "--applicationName", "Patchbay", "--Logging:LogLevel:Default", "Warning",
             "--Automation:Token", AutomationToken, "--Automation:Email", DemoData.AgentEmail }]));
        using var http = new HttpClient();
        for (var i = 0; i < 120; i++)
        {
            try { if ((await http.GetAsync(Url + "/health")).IsSuccessStatusCode) return; } catch (HttpRequestException) { }
            if (_app.IsFaulted) await _app;
            await Task.Delay(250);
        }
        throw new Exception("The app didn't start.");
    }

    private static string FindRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "src", "Patchbay"))) return Path.Combine(d.FullName, "src", "Patchbay");
        throw new Exception("src/Patchbay not found");
    }

    internal static string Root => FindRoot();

    private static HttpClient Browser() => new(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(Url) };

    internal static string Token(string html) => Regex.Match(html, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;

    private static async Task<HttpResponseMessage> Post(HttpClient http, string page, string url, Dictionary<string, string> fields)
    {
        fields["__RequestVerificationToken"] = Token(await http.GetStringAsync(page));
        return await http.PostAsync(url, new FormUrlEncodedContent(fields));
    }

    private static async Task<HttpClient> SignedIn(string email)
    {
        await Start();
        var http = Browser();
        var r = await Post(http, "/login", "/login", new() { ["Email"] = email, ["Password"] = DemoData.Password });
        Check.Equal(HttpStatusCode.Redirect, r.StatusCode, "sign-in");
        return http;
    }

    private static HttpClient Script(string token = AutomationToken)
    {
        var http = Browser();
        http.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return http;
    }

    private static HttpContent Json(string text) => System.Net.Http.Json.JsonContent.Create(new { text });

    /// <summary>Raises a ticket as staff, then has an agent add tags to it. Returns its number.</summary>
    private static async Task<string> TaggedTicket(string title, string tags)
    {
        var staff = await SignedIn(DemoData.StaffEmail);
        var made = await Post(staff, "/tickets/new", "/tickets/new", new()
            { ["Title"] = title, ["Description"] = "approved", ["Category"] = "3", ["Impact"] = "Low", ["Urgency"] = "Low" });
        var id = made.Headers.Location!.ToString().Split('/')[^1].Split('?')[0];
        if (tags != "")
        {
            var agent = await SignedIn(DemoData.AgentEmail);
            await Post(agent, $"/tickets/{id}", $"/tickets/{id}?handler=Edit", new()
                { ["Category"] = "3", ["Impact"] = "Low", ["Urgency"] = "Low", ["Tags"] = tags });
        }
        return id;
    }

    [Test] public async Task Automation_needs_the_right_token()
    {
        await Start();
        foreach (var http in new[] { Browser(), Script("wrong"), Script(AutomationToken + "x"), await SignedIn(DemoData.AdminEmail) })
            Check.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("/api/automation/queue")).StatusCode);
        Check.Equal(HttpStatusCode.OK, (await Script().GetAsync("/api/automation/queue")).StatusCode);
        Check.True((await Script().GetAsync("/admin/users")).StatusCode == HttpStatusCode.Redirect, "the token opened a normal page");
    }

    [Test] public async Task Automation_only_touches_approved_tickets()
    {
        var id = await TaggedTicket("Not approved yet", "");
        Check.True(!(await Script().GetStringAsync("/api/automation/queue")).Contains("Not approved yet"), "an unapproved ticket was in the queue");
        foreach (var step in new[] { "finish", "fail" })
            Check.Equal(HttpStatusCode.UnprocessableEntity, (await Script().PostAsync($"/api/automation/tickets/{id}/{step}", Json("Done"))).StatusCode, step);
    }

    [Test] public async Task Automation_finishes_an_approved_ticket()
    {
        var id = await TaggedTicket("Approved starter", "approved, starter");
        Check.True((await Script().GetStringAsync("/api/automation/queue")).Contains("Approved starter"), "missing from the queue");
        Check.Equal(HttpStatusCode.NoContent, (await Script().PostAsync($"/api/automation/tickets/{id}/start", null)).StatusCode, "start");
        Check.Equal(HttpStatusCode.NoContent, (await Script().PostAsync($"/api/automation/tickets/{id}/finish", Json("Account made by script"))).StatusCode, "finish");
        Check.True(!(await Script().GetStringAsync("/api/automation/queue")).Contains("Approved starter"), "still in the queue");
        Check.True((await (await SignedIn(DemoData.StaffEmail)).GetStringAsync($"/tickets/{id}")).Contains("Account made by script"), "the requester can't see the answer");
    }

    [Test] public async Task Automation_hands_a_failed_ticket_back()
    {
        var id = await TaggedTicket("Broken starter", "approved, starter");
        Check.Equal(HttpStatusCode.NoContent, (await Script().PostAsync($"/api/automation/tickets/{id}/fail", Json("Secret reason"))).StatusCode);
        Check.True(!(await Script().GetStringAsync("/api/automation/queue")).Contains("Broken starter"), "it would be tried again");
        Check.True(!(await (await SignedIn(DemoData.StaffEmail)).GetStringAsync($"/tickets/{id}")).Contains("Secret reason"), "staff saw the internal note");
        var page = await (await SignedIn(DemoData.AgentEmail)).GetStringAsync($"/tickets/{id}");
        Check.True(page.Contains("Secret reason") && page.Contains("automation-failed"), "the team can't see what went wrong");
    }

    [Test] public async Task Signed_out_visitors_are_sent_to_login()
    {
        await Start();
        foreach (var url in new[] { "/", "/tickets", "/tickets/1", "/board", "/admin/users", "/export/tickets.csv", "/api/search?q=a", "/attachments/1" })
        {
            var r = await Browser().GetAsync(url);
            Check.True(r.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.Unauthorized, $"{url} gave {r.StatusCode}");
        }
    }

    [Test] public async Task A_ticket_link_from_another_tool_survives_sign_in()
    {
        await Start();
        var http = Browser();
        var login = (await http.GetAsync("/tickets/new")).Headers.Location!.PathAndQuery;
        var signedIn = await Post(http, login, login, new() { ["Email"] = DemoData.AgentEmail, ["Password"] = DemoData.Password });
        Check.Equal("/tickets/new", signedIn.Headers.Location!.ToString());
        var page = await http.GetStringAsync("/tickets/new");
        // app.js fills in the form through these, so a rename must not break it quietly.
        foreach (var hook in new[] { "data-new-ticket", "data-prefilled hidden", "data-name=\"Security\"", "name=\"Impact\" value=\"Low\"", "name=\"Urgency\" value=\"High\"" })
            Check.True(page.Contains(hook), hook);
        // The guide search must not send text that a link filled in before the person has read it.
        Check.True((await http.GetStringAsync("/js/app.js")).Contains("guideInput.value && !newTicket?.dataset.filled"), "the guide search would send the title early");
    }

    [Test] public async Task Staff_are_kept_out_of_team_pages()
    {
        var http = await SignedIn(DemoData.StaffEmail);
        foreach (var url in new[] { "/board", "/reports", "/assets", "/assets/1", "/assets/edit", "/assets/import", "/kb/edit", "/admin/users", "/admin/settings", "/admin/activity", "/export/tickets.csv", "/export/assets.csv" })
            Check.True((await http.GetAsync(url)).Headers.Location?.ToString().Contains("/denied") == true, $"{url} was open to staff");
        Check.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/kb/7")).StatusCode, "team-only guide");
    }

    [Test] public async Task Agents_are_kept_out_of_admin()
    {
        var http = await SignedIn(DemoData.AgentEmail);
        Check.Equal(HttpStatusCode.OK, (await http.GetAsync("/board")).StatusCode);
        Check.True((await http.GetAsync("/admin/users")).Headers.Location?.ToString().Contains("/denied") == true, "admin was open to agents");
    }

    [Test] public async Task Every_page_opens_for_an_admin()
    {
        var http = await SignedIn(DemoData.AdminEmail);
        foreach (var url in new[] { "/", "/tickets", "/tickets?view=all&q=wi-fi&priority=High&sort=newest&p=1", "/tickets?view=all&p=9999", "/tickets/new", "/tickets/5", "/board", "/assets", "/assets/1", "/assets/edit", "/assets/edit/1", "/assets/import", "/assets/import?handler=Template", "/kb", "/kb/1", "/kb/edit", "/kb/edit/1", "/reports?days=90", "/admin/users", "/admin/users/new", "/admin/users/1", "/admin/settings", "/admin/activity", "/profile", "/notifications", "/api/search?q=laptop", "/api/notifications", "/export/tickets.csv?view=open", "/export/assets.csv" })
            Check.Equal(HttpStatusCode.OK, (await http.GetAsync(url)).StatusCode, url);
        Check.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/tickets/99999")).StatusCode);
    }

    [Test] public async Task Forms_without_a_token_are_refused()
    {
        var http = await SignedIn(DemoData.AdminEmail);
        Check.Equal(HttpStatusCode.BadRequest, (await http.PostAsync("/tickets/5?handler=Assign", new FormUrlEncodedContent([]))).StatusCode);
        Check.Equal(HttpStatusCode.BadRequest, (await http.PostAsync("/api/board/move", new StringContent("{\"id\":5,\"status\":\"Closed\"}", System.Text.Encoding.UTF8, "application/json"))).StatusCode);
    }

    [Test] public async Task The_board_moves_tickets_and_explains_refusals()
    {
        var http = await SignedIn(DemoData.AgentEmail);
        var board = await http.GetStringAsync("/board");
        var id = Regex.Match(board, "data-card=\"(\\d+)\" data-status=\"New\"").Groups[1].Value;
        async Task<HttpResponseMessage> Move(string status)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/api/board/move") { Content = new StringContent($"{{\"id\":{id},\"status\":\"{status}\"}}", System.Text.Encoding.UTF8, "application/json") };
            request.Headers.Add("X-CSRF", Regex.Match(board, "name=\"csrf\" content=\"([^\"]+)\"").Groups[1].Value);
            return await http.SendAsync(request);
        }
        Check.Equal(HttpStatusCode.NoContent, (await Move("InProgress")).StatusCode);
        var refused = await Move("Resolved");
        Check.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
        Check.True((await refused.Content.ReadAsStringAsync()).Contains("how it was fixed"), "No reason was given");
    }

    [Test] public async Task A_ticket_travels_from_staff_to_fixed()
    {
        var staff = await SignedIn(DemoData.StaffEmail);
        var made = await Post(staff, "/tickets/new", "/tickets/new", new() { ["Title"] = "Test <b>ticket</b>", ["Description"] = "Hello", ["Category"] = "1", ["Impact"] = "Low", ["Urgency"] = "High" });
        var url = made.Headers.Location!.ToString();
        Check.True((await staff.GetStringAsync(url)).Contains("Test &lt;b&gt;ticket"), "Title wasn't shown safely");

        var agent = await SignedIn(DemoData.AgentEmail);
        await Post(agent, url, url + "?handler=Reply", new() { ["body"] = "Private thoughts", ["note"] = "true" });
        await Post(agent, url, url + "?handler=Status", new() { ["to"] = "Resolved", ["resolution"] = "Turned it off and on" });
        var seen = await staff.GetStringAsync(url);
        Check.True(seen.Contains("Turned it off and on"), "The fix isn't shown");
        Check.True(!seen.Contains("Private thoughts"), "An internal note leaked");
    }

    [Test] public async Task Merging_and_importing_work_from_the_pages()
    {
        var staff = await SignedIn(DemoData.StaffEmail);
        async Task<string> Raise() => (await Post(staff, "/tickets/new", "/tickets/new", new() { ["Title"] = "Same thing", ["Description"] = "d", ["Category"] = "1" })).Headers.Location!.ToString();
        var (main, copy) = (await Raise(), await Raise());
        var agent = await SignedIn(DemoData.AgentEmail);
        Check.Equal(main, (await Post(agent, copy, copy + "?handler=Merge", new() { ["into"] = "T-" + main.Split('/')[^1] })).Headers.Location!.ToString());
        Check.True((await agent.GetStringAsync(main)).Contains("Also reported in"), "The duplicate isn't listed");
        Check.True((await staff.GetStringAsync(copy)).Contains("Being fixed with another ticket"), "Staff aren't told");
        Check.Equal(copy, (await Post(agent, main, copy + "?handler=Merge", new() { ["into"] = "banana" })).Headers.Location!.ToString());

        var form = new MultipartFormDataContent { { new StringContent(Token(await agent.GetStringAsync("/assets/import"))), "__RequestVerificationToken" }, { new StringContent("Tag,Name,Type\nIMP-1,Imported laptop,Laptop"), "file", "kit.csv" } };
        Check.Equal("/assets", (await agent.PostAsync("/assets/import", form)).Headers.Location?.ToString());
        Check.True((await agent.GetStringAsync("/assets?q=IMP-1")).Contains("Imported laptop"), "Import is missing");
    }

    [Test] public async Task Attachments_follow_ticket_access()
    {
        var staff = await SignedIn(DemoData.StaffEmail);
        MultipartFormDataContent Form(string token, string file) => new()
        {
            { new StringContent(token), "__RequestVerificationToken" }, { new StringContent("With a file"), "Title" }, { new StringContent("d"), "Description" },
            { new StringContent("1"), "Category" }, { new ByteArrayContent("hello"u8.ToArray()), "attachments", file }
        };
        var token = Token(await staff.GetStringAsync("/tickets/new"));
        Check.True((await (await staff.PostAsync("/tickets/new", Form(token, "virus.html"))).Content.ReadAsStringAsync()).Contains("can&#x27;t be attached"), "HTML files must be refused");
        var url = (await staff.PostAsync("/tickets/new", Form(token, "log.txt"))).Headers.Location!.ToString();
        var file = Regex.Match(await staff.GetStringAsync(url), "/attachments/\\d+").Value;
        var r = await staff.GetAsync(file);
        Check.Equal("hello", await r.Content.ReadAsStringAsync());
        Check.Equal("attachment", r.Content.Headers.ContentDisposition!.DispositionType);
        var other = await SignedIn("marcus@larkfield.example");
        Check.Equal(HttpStatusCode.NotFound, (await other.GetAsync(file)).StatusCode, "another person's file");
        Check.Equal(HttpStatusCode.NotFound, (await other.GetAsync(url)).StatusCode, "another person's ticket");
    }

    [Test] public async Task Reset_password_signs_out_and_forces_a_new_one()
    {
        var admin = await SignedIn(DemoData.AdminEmail);
        var person = await SignedIn("owen@larkfield.example");
        var id = Regex.Match(await admin.GetStringAsync("/admin/users?q=owen"), "/admin/users/(\\d+)").Groups[1].Value;
        var page = await (await Post(admin, $"/admin/users/{id}", $"/admin/users/{id}?handler=Reset", [])).Content.ReadAsStringAsync();
        var temporary = Regex.Match(page, "data-copy-source>([^<]+)<").Groups[1].Value;
        Check.Equal(HttpStatusCode.Redirect, (await person.GetAsync("/")).StatusCode, "old session");
        var fresh = Browser();
        await Post(fresh, "/login", "/login", new() { ["Email"] = "owen@larkfield.example", ["Password"] = temporary });
        Check.Equal("/profile", (await fresh.GetAsync("/")).Headers.Location?.ToString());
        await Post(fresh, "/profile", "/profile?handler=Password", new() { ["current"] = temporary, ["password"] = "my own password", ["again"] = "my own password" });
        Check.Equal(HttpStatusCode.OK, (await fresh.GetAsync("/")).StatusCode, "after choosing a password");
    }

    [Test] public async Task Admin_adds_a_person_who_can_sign_out()
    {
        var admin = await SignedIn(DemoData.AdminEmail);
        var page = await (await Post(admin, "/admin/users/new", "/admin/users/new", new() { ["name"] = "New Starter", ["email"] = "new@larkfield.example", ["role"] = "Staff", ["active"] = "true" })).Content.ReadAsStringAsync();
        Check.True(page.Contains("data-copy-source"), "No temporary password was shown");
        Check.True(Regex.IsMatch(page, "action=\"/logout\"[^>]*>.*?__RequestVerificationToken", RegexOptions.Singleline), "Sign-out form has no token");
        Check.Equal("/login", (await Post(admin, "/", "/logout", [])).Headers.Location?.ToString());
        Check.Equal(HttpStatusCode.Redirect, (await admin.GetAsync("/")).StatusCode, "after signing out");
    }
}
