namespace Patchbay.Services;

/// <summary>Every minute: warns about overdue tickets and closes ones resolved a while ago.</summary>
public sealed class Housekeeping(IServiceScopeFactory scopes, ILogger<Housekeeping> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                var tickets = scope.ServiceProvider.GetRequiredService<TicketService>();
                tickets.CloseOldResolved();
                tickets.AlertOverdue();
            }
            catch (Exception e) { log.LogError(e, "Housekeeping failed and will try again in a minute."); }
        }
        while (await Tick(timer, stop));
    }

    private static async Task<bool> Tick(PeriodicTimer timer, CancellationToken stop)
    {
        try { return await timer.WaitForNextTickAsync(stop); }
        catch (OperationCanceledException) { return false; }
    }
}
