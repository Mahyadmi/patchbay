using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.HttpOverrides;
using Patchbay;

var builder = WebApplication.CreateBuilder(args);

var paths = new DataPaths(Path.GetFullPath(builder.Configuration["DataPath"] ?? Path.Combine(builder.Environment.ContentRootPath, "storage")));
Directory.CreateDirectory(paths.Root);

// A public demo gives each visitor a private copy of the demo data. See DemoWorkspaces.
var publicDemo = builder.Configuration.GetValue<bool>("PublicDemo");
if (publicDemo)
{
    builder.Services.AddSingleton(s => new DemoWorkspaces(paths, s.GetRequiredService<TimeProvider>(), s.GetRequiredService<ILogger<DemoWorkspaces>>()));
    builder.Services.AddHostedService(s => s.GetRequiredService<DemoWorkspaces>());
    builder.Services.AddScoped(s => s.GetRequiredService<IHttpContextAccessor>().HttpContext?.Items[DemoWorkspaces.ItemKey] as DataPaths
        ?? s.GetRequiredService<DemoWorkspaces>().Template);
}
else
{
    builder.Services.AddSingleton(paths);
    builder.Services.AddHostedService<Housekeeping>();
}
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<LiveUpdates>();
// A public demo never sends email, whatever the settings say.
var email = publicDemo ? new EmailOptions() : builder.Configuration.GetSection("Email").Get<EmailOptions>() ?? new EmailOptions();
builder.Services.AddSingleton(email);
builder.Services.AddScoped<EmailOutbox>();
if (email.IsOn) builder.Services.AddHostedService<EmailWorker>();
builder.Services.AddScoped<Db>();
builder.Services.AddScoped<AuditService>();
builder.Services.AddScoped<UserService>();
builder.Services.AddScoped<SettingsService>();
builder.Services.AddScoped<NotificationService>();
builder.Services.AddScoped<TicketService>();
builder.Services.AddScoped<AssetService>();
builder.Services.AddScoped<AssetImport>();
builder.Services.AddScoped<ArticleService>();
builder.Services.AddScoped<ReportService>();
builder.Services.AddScoped<AttachmentStore>();
builder.Services.AddScoped<CurrentUser>();
builder.Services.AddHttpContextAccessor();

builder.Services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(paths.Keys)).SetApplicationName("Patchbay");
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o =>
{
    o.Cookie.Name = "patchbay";
    o.Cookie.SameSite = SameSiteMode.Lax;
    o.LoginPath = "/login";
    o.AccessDeniedPath = "/denied";
    o.ExpireTimeSpan = TimeSpan.FromDays(14);
    o.Events.OnValidatePrincipal = Session.Validate;
});
builder.Services.AddAuthorizationBuilder()
    .AddPolicy("Agent", p => p.RequireRole(nameof(Role.Agent), nameof(Role.Admin)))
    .AddPolicy("Admin", p => p.RequireRole(nameof(Role.Admin)));

builder.Services.AddRazorPages(o =>
{
    // Everything needs a sign-in unless it is listed here.
    o.Conventions.AuthorizeFolder("/");
    foreach (var page in new[] { "/Login", "/Setup", "/Error", "/Denied" }) o.Conventions.AllowAnonymousToPage(page);
    foreach (var page in new[] { "/Board", "/Reports", "/Kb/Edit" }) o.Conventions.AuthorizePage(page, "Agent");
    o.Conventions.AuthorizeFolder("/Assets", "Agent");
    o.Conventions.AuthorizeFolder("/Admin", "Admin");
});
// Lets the board send statuses by name, like "Waiting", instead of by number.
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));
builder.Services.AddRouting(o => o.LowercaseUrls = true);
builder.Services.AddAntiforgery(o => o.HeaderName = "X-CSRF");
builder.Services.Configure<FormOptions>(o => o.MultipartBodyLengthLimit = 55 * 1024 * 1024);
builder.WebHost.ConfigureKestrel(o => { o.Limits.MaxRequestBodySize = 56 * 1024 * 1024; o.AddServerHeader = false; });

// Slows down password guessing across many accounts. Each account also locks by itself.
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("login", http => HttpMethods.IsPost(http.Request.Method)
        ? RateLimitPartition.GetFixedWindowLimiter(http.Connection.RemoteIpAddress?.ToString() ?? "?",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1) })
        : RateLimitPartition.GetNoLimiter("view"));
});

var app = builder.Build();

if (publicDemo) app.Services.GetRequiredService<DemoWorkspaces>().MakeTemplate();
else
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<Db>();
    Schema.Upgrade(db);
    if (app.Configuration.GetValue<bool>("Demo") && !scope.ServiceProvider.GetRequiredService<UserService>().AnyExist())
        DemoData.Fill(db);
}

// Behind a hosting company's proxy, these headers carry the visitor's address and say the site uses HTTPS.
if (app.Configuration.GetValue<bool>("BehindProxy"))
{
    var forwarded = new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto };
    forwarded.KnownIPNetworks.Clear();
    forwarded.KnownProxies.Clear();
    app.UseForwardedHeaders(forwarded);
    app.UseHsts();
}
app.UseExceptionHandler("/error");
app.UseStatusCodePagesWithReExecute("/error", "?code={0}");
app.Use(async (http, next) =>
{
    var h = http.Response.Headers;
    h.ContentSecurityPolicy = "default-src 'self'; img-src 'self' data:; style-src 'self' 'unsafe-inline'; object-src 'none'; base-uri 'none'; form-action 'self'; frame-ancestors 'none'";
    h.XContentTypeOptions = "nosniff";
    h["Referrer-Policy"] = "same-origin";
    await next();
});
app.UseStaticFiles();
app.UseRouting();
app.UseRateLimiter();
if (publicDemo)
    app.Use((http, next) =>
    {
        http.Items[DemoWorkspaces.ItemKey] = http.RequestServices.GetRequiredService<DemoWorkspaces>().For(http);
        return next();
    });
app.UseAuthentication();
app.UseAuthorization();
app.Use(async (http, next) =>
{
    // Someone with a temporary password has to choose their own before doing anything else.
    if (http.Items[CurrentUser.ItemKey] is User { MustChangePassword: true }
        && !http.Request.Path.StartsWithSegments("/profile") && !http.Request.Path.StartsWithSegments("/logout"))
    {
        http.Response.Redirect("/profile");
        return;
    }
    await next();
});
app.MapRazorPages();
app.MapApi();
app.MapAutomation();

if (app.Configuration.GetValue<bool>("OpenBrowser"))
    app.Lifetime.ApplicationStarted.Register(() => Browser.Open(app));

app.Run();

/// <summary>Lets the test project start the app.</summary>
public partial class Program;
