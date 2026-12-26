using System.Security.Cryptography;
using System.Text;

namespace Patchbay;

public sealed record AutomationMessage(string? Text);
public sealed record QueuedTicket(long Id, string Ref, string Title, string Description, string Status, string Requester, string RequesterEmail, List<string> Tags);

/// <summary>
/// Lets a script work on tickets that a person has approved, for example to create an account in
/// Active Directory. It is off unless a token is set, and always off in the public demo.
///
/// A script only sees open tickets tagged "approved". Only the IT team can add tags, so nobody
/// can approve their own request by writing something in it.
/// </summary>
public static class Automation
{
    public const string ApprovedTag = "approved";
    public const string FailedTag = "automation-failed";
    public const int MinTokenLength = 32;

    public static void MapAutomation(this WebApplication app)
    {
        var token = app.Configuration["Automation:Token"];
        if (string.IsNullOrWhiteSpace(token) || app.Configuration.GetValue<bool>("PublicDemo")) return;
        if (token.Length < MinTokenLength)
            throw new InvalidOperationException($"Automation:Token must be at least {MinTokenLength} characters.");
        var email = app.Configuration["Automation:Email"];
        var expected = SHA256.HashData(Encoding.UTF8.GetBytes(token));

        var api = app.MapGroup("/api/automation").AllowAnonymous().AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            var header = http.Request.Headers.Authorization.ToString();
            var sent = header.StartsWith("Bearer ", StringComparison.Ordinal) ? header[7..] : "";
            // Hashing first gives both sides the same length, and FixedTimeEquals doesn't leak how much matched.
            if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(sent)), expected))
                return Error("The automation token is missing or wrong.", StatusCodes.Status401Unauthorized);

            // The script acts as a normal IT account, so its work shows up under that name in each ticket.
            var account = http.RequestServices.GetRequiredService<UserService>().Agents()
                .Find(u => string.Equals(u.Email, email, StringComparison.OrdinalIgnoreCase));
            if (account is null)
                return Error("Automation:Email must be the address of an active IT team account.", StatusCodes.Status403Forbidden);
            http.Items[CurrentUser.ItemKey] = account;

            try { return await next(context); }
            catch (RuleException e) { return Error(e.Message, StatusCodes.Status422UnprocessableEntity); }
        });

        api.MapGet("/queue", (CurrentUser me, TicketService tickets, UserService users) =>
            tickets.Search(new TicketFilter { View = "open", Tag = ApprovedTag, Sort = "due" }, me.User, 50).Items
                .Where(t => t.Status != TicketStatus.Waiting)
                .Select(t => new QueuedTicket(t.Id, t.Ref, t.Title, t.Description, t.Status.ToString(),
                    t.RequesterName, users.Find(t.RequesterId)!.Email, tickets.Tags(t.Id))));

        api.MapPost("/tickets/{id:long}/start", (long id, CurrentUser me, TicketService tickets) =>
        {
            Approved(id, me, tickets);
            tickets.Assign(id, me.Id, me.User);
            return Results.NoContent();
        });

        api.MapPost("/tickets/{id:long}/finish", (long id, AutomationMessage message, CurrentUser me, TicketService tickets) =>
        {
            Approved(id, me, tickets);
            tickets.SetStatus(id, TicketStatus.Resolved, me.User, message.Text);
            return Results.NoContent();
        });

        // Hands the ticket back to a person. Taking the approval away stops the script from trying again and again.
        api.MapPost("/tickets/{id:long}/fail", (long id, AutomationMessage message, CurrentUser me, TicketService tickets) =>
        {
            var ticket = Approved(id, me, tickets);
            tickets.Reply(id, me.User, message.Text ?? "", isNote: true);
            var tags = tickets.Tags(id).Where(t => t != ApprovedTag).Append(FailedTag);
            tickets.EditDetails(id, ticket.Impact, ticket.Urgency, ticket.CategoryId, ticket.AssetId, string.Join(',', tags), me.User);
            tickets.Assign(id, null, me.User);
            return Results.NoContent();
        });
    }

    private static Ticket Approved(long id, CurrentUser me, TicketService tickets)
    {
        var ticket = tickets.Find(id, me.User);
        return ticket is { IsOpen: true } && tickets.Tags(id).Contains(ApprovedTag)
            ? ticket : throw new RuleException("Only an open ticket tagged \"approved\" can be automated.");
    }

    private static IResult Error(string message, int code) => Results.Json(new { error = message }, statusCode: code);
}
