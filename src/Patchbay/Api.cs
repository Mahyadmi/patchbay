using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;

namespace Patchbay;

public sealed record MoveRequest(long Id, TicketStatus Status, string? Resolution);
public sealed record SearchHit(string Group, string Title, string Detail, string Url, string Icon);

/// <summary>Small JSON endpoints used by the page scripts, plus downloads.</summary>
public static class Api
{
    public static void MapApi(this WebApplication app)
    {
        app.MapGet("/health", () => Results.Text("ok"));

        app.MapPost("/logout", async (HttpContext http, IAntiforgery csrf) =>
        {
            if (!await csrf.IsRequestValidAsync(http)) return Results.BadRequest();
            await http.SignOutAsync();
            return Results.Redirect("/login");
        });

        var api = app.MapGroup("/api").RequireAuthorization();

        api.MapGet("/search", (string? q, CurrentUser me, TicketService tickets, AssetService assets, ArticleService articles, UserService users) =>
        {
            if (string.IsNullOrWhiteSpace(q)) return [];
            var hits = tickets.Search(new TicketFilter { View = "all", Q = q }, me.User, 6).Items
                .Select(t => new SearchHit("Tickets", t.Title, $"{t.Ref}, {Labels.Of(t.Status).ToLowerInvariant()}", $"/tickets/{t.Id}", "ticket")).ToList();
            hits.AddRange(articles.Search(q, null, me.User, 4).Select(a => new SearchHit("Guides", a.Title, a.Summary, $"/kb/{a.Id}", "book-open")));
            if (me.IsAgent)
                hits.AddRange(assets.Search(new AssetFilter { Q = q }).Take(4).Select(a => new SearchHit("Equipment", a.Name, a.OwnerName is null ? a.Tag : $"{a.Tag}, {a.OwnerName}", $"/assets/{a.Id}", "monitor-smartphone")));
            if (me.IsAdmin)
                hits.AddRange(users.All(q).Take(4).Select(u => new SearchHit("People", u.Name, u.Email, $"/admin/users/{u.Id}", "user")));
            return hits;
        });

        api.MapGet("/guides", (string? q, CurrentUser me, ArticleService articles) => string.IsNullOrWhiteSpace(q) ? []
            : articles.Search(q, null, me.User, 3).Select(a => new { a.Title, a.Summary, Url = $"/kb/{a.Id}" }));

        api.MapGet("/notifications", (CurrentUser me, NotificationService notify, TimeProvider clock) => new
        {
            unread = notify.Unread(me.Id),
            items = notify.Latest(me.Id, 8).Select(n => new { n.Id, n.Text, n.Url, n.IsRead, when = Labels.Ago(n.CreatedAt, clock.GetUtcNow().UtcDateTime) })
        });

        api.MapPost("/notifications/read", async (HttpContext http, IAntiforgery csrf, CurrentUser me, NotificationService notify) =>
        {
            if (!await csrf.IsRequestValidAsync(http)) return Results.BadRequest();
            notify.MarkRead(me.Id);
            return Results.NoContent();
        });

        // Server-Sent Events: the browser keeps this open and we write to it when something happens.
        api.MapGet("/events", async (HttpContext http, CurrentUser me, DataPaths workspace, LiveUpdates live, IHostApplicationLifetime app) =>
        {
            http.Response.ContentType = "text/event-stream";
            http.Response.Headers.CacheControl = "no-store";
            var userId = me.Id;
            http.RequestServices.GetRequiredService<Db>().Dispose(); // don't hold a connection for hours
            var (id, messages) = live.Connect(workspace, userId);
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted, app.ApplicationStopping);
            try
            {
                await http.Response.WriteAsync("retry: 3000\n\n", stop.Token);
                await http.Response.Body.FlushAsync(stop.Token);
                await foreach (var text in messages.ReadAllAsync(stop.Token))
                {
                    await http.Response.WriteAsync($"data: {text.ReplaceLineEndings(" ")}\n\n", stop.Token);
                    await http.Response.Body.FlushAsync(stop.Token);
                }
            }
            catch (OperationCanceledException) { /* the tab closed */ }
            finally { live.Disconnect(id); }
        });

        api.MapPost("/board/move", async (HttpContext http, IAntiforgery csrf, MoveRequest move, CurrentUser me, TicketService tickets) =>
        {
            if (!await csrf.IsRequestValidAsync(http)) return Results.BadRequest();
            try
            {
                tickets.SetStatus(move.Id, move.Status, me.User, move.Resolution);
                return Results.NoContent();
            }
            catch (RuleException e) { return Results.Json(new { error = e.Message }, statusCode: 422); }
        }).RequireAuthorization("Agent");

        app.MapGet("/attachments/{id:long}", (long id, HttpContext http, CurrentUser me, AttachmentStore store, TicketService tickets) =>
        {
            var file = store.Find(id);
            var visible = file is not null && tickets.Find(file.TicketId, me.User) is not null && (me.IsAgent || file.EventKind != EventKind.Note);
            if (!visible || !File.Exists(store.PathOf(file!))) return Results.NotFound();
            http.Response.Headers.CacheControl = "private, max-age=3600";
            var type = AttachmentStore.Types.GetValueOrDefault(Path.GetExtension(file!.FileName), "application/octet-stream");
            // Only images open in the browser. Everything else downloads.
            return Results.File(store.PathOf(file), type, AttachmentStore.IsImage(file.FileName) ? null : file.FileName);
        }).RequireAuthorization();

        app.MapGet("/export/tickets.csv", ([AsParameters] ExportQuery query, CurrentUser me, TicketService tickets) =>
        {
            var filter = new TicketFilter { View = query.View ?? "all", Q = query.Q, Priority = query.Priority, Category = query.Category, Assignee = query.Assignee, Tag = query.Tag, Sort = "newest" };
            var rows = tickets.Search(filter, me.User, 100_000).Items.Select(t => new object?[]
                { t.Ref, t.Title, Labels.Of(t.Status), Labels.Of(t.Priority), t.CategoryName, t.RequesterName, t.AssigneeName, t.CreatedAt, t.DueAt, t.ResolvedAt, t.Rating, t.Resolution });
            return Results.File(Csv.Build(["Ticket", "Title", "Status", "Priority", "Category", "Requester", "Assignee", "Raised", "Due", "Resolved", "Rating", "Resolution"], rows), "text/csv", "tickets.csv");
        }).RequireAuthorization("Agent");

        app.MapGet("/export/assets.csv", (AssetService assets) => Results.File(Csv.Build(
            ["Tag", "Name", "Type", "Status", "Serial", "Location", "Owner", "Purchased", "Warranty until", "Notes"],
            assets.Search(new AssetFilter()).Select(a => new object?[] { a.Tag, a.Name, Labels.Of(a.Kind), Labels.Of(a.Status), a.Serial, a.Location, a.OwnerName, a.PurchasedOn, a.WarrantyUntil, a.Notes })),
            "text/csv", "equipment.csv")).RequireAuthorization("Agent");
    }
}

public sealed record ExportQuery(string? View, string? Q, Priority? Priority, long? Category, long? Assignee, string? Tag);
