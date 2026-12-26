using System.Net;
using System.Text.RegularExpressions;
using Patchbay.Data;

namespace Patchbay.Tests;

/// <summary>The public demo: every visitor must be alone in their own copy.</summary>
public sealed class PublicDemoTests
{
    private const string Url = "http://127.0.0.1:5098";
    private static readonly string Data = Directory.CreateTempSubdirectory("patchbay-public").FullName;
    private static Task? _app;

    private static async Task<HttpClient> Visitor(string? email = null)
    {
        using var probe = new HttpClient();
        _app ??= Task.Run(() => typeof(Program).Assembly.EntryPoint!.Invoke(null,
            [new[] { "--Urls", Url, "--DataPath", Data, "--OpenBrowser", "false", "--PublicDemo", "true", "--BehindProxy", "true", "--contentRoot", WebTests.Root, "--applicationName", "Patchbay", "--Logging:LogLevel:Default", "Error" }]));
        for (var i = 0; ; i++)
        {
            try { if ((await probe.GetAsync(Url + "/health")).IsSuccessStatusCode) break; } catch (HttpRequestException) { }
            if (_app.IsFaulted) await _app;
            if (i > 160) throw new Exception("The demo didn't start.");
            await Task.Delay(250);
        }
        var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(Url) };
        if (email is not null)
            Check.Equal("/", (await Post(http, "/login", "/login", new() { ["Email"] = email, ["Password"] = DemoData.Password })).Headers.Location?.ToString(), "sign-in");
        return http;
    }

    private static async Task<HttpResponseMessage> Post(HttpClient http, string page, string url, Dictionary<string, string> fields)
    {
        fields["__RequestVerificationToken"] = WebTests.Token(await http.GetStringAsync(page));
        return await http.PostAsync(url, new FormUrlEncodedContent(fields));
    }

    private static int Copies() => Directory.Exists(Path.Combine(Data, "visitors")) ? Directory.GetDirectories(Path.Combine(Data, "visitors")).Length : 0;

    [Test] public async Task Visitors_never_see_each_others_changes()
    {
        var one = await Visitor(DemoData.AdminEmail);
        var two = await Visitor(DemoData.AdminEmail);
        await Post(one, "/tickets/new", "/tickets/new", new() { ["Title"] = "Only for visitor one", ["Description"] = "x", ["Category"] = "1" });
        Check.True((await one.GetStringAsync("/tickets?view=all&q=visitor+one")).Contains("Only for visitor one"), "Own ticket is missing");
        Check.True(!(await two.GetStringAsync("/tickets?view=all&q=visitor+one")).Contains("Only for visitor one"), "Another visitor's ticket leaked");
    }

    [Test] public async Task Changing_a_password_affects_nobody_else()
    {
        var one = await Visitor(DemoData.AdminEmail);
        await Post(one, "/profile", "/profile?handler=Password", new() { ["current"] = DemoData.Password, ["password"] = "something else 1", ["again"] = "something else 1" });
        Check.Equal(HttpStatusCode.OK, (await one.GetAsync("/")).StatusCode);
        await Visitor(DemoData.AdminEmail); // would fail if the demo password had changed
    }

    [Test] public async Task Just_looking_makes_no_copy()
    {
        var http = await Visitor();
        var before = Copies();
        for (var i = 0; i < 5; i++) await http.GetAsync("/login");
        Check.Equal(before, Copies());
    }

    [Test] public async Task An_old_session_gets_a_fresh_copy_instead_of_an_error()
    {
        var http = await Visitor(DemoData.StaffEmail);
        foreach (var folder in Directory.GetDirectories(Path.Combine(Data, "visitors")))
            for (var i = 0; ; i++)
                // Windows refuses until the app has closed the file, which can be just after it answers.
                try { Directory.Delete(folder, true); break; } catch (IOException) when (i < 50) { await Task.Delay(100); }
        Check.Equal(HttpStatusCode.OK, (await http.GetAsync("/")).StatusCode);
    }

    [Test] public async Task Made_up_visitor_ids_cannot_choose_a_folder()
    {
        var http = await Visitor();
        var request = new HttpRequestMessage(HttpMethod.Post, "/login");
        request.Headers.Add("Cookie", "patchbay-visitor=../../templates");
        var r = await http.SendAsync(request);
        Check.True(Regex.IsMatch(string.Join(';', r.Headers.GetValues("Set-Cookie")), "patchbay-visitor=[0-9a-f]{32}"), "A new id should have been given");
    }

    [Test] public async Task Cookies_are_secure_behind_https()
    {
        var http = await Visitor();
        http.DefaultRequestHeaders.Add("X-Forwarded-Proto", "https");
        var r = await Post(http, "/login", "/login", new() { ["Email"] = DemoData.StaffEmail, ["Password"] = DemoData.Password });
        // The secure token cookie isn't sent back over plain HTTP, so this checks the cookies that were set.
        Check.True(r.Headers.GetValues("Set-Cookie").Where(c => c.StartsWith("patchbay")).All(c => c.Contains("secure", StringComparison.OrdinalIgnoreCase)), "A cookie wasn't marked secure");
    }
}
