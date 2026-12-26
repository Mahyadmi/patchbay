using System.Net;
using System.Net.Mail;

namespace Patchbay.Services;

/// <summary>Filled from the "Email" section of the settings. Email stays off while Host is empty.</summary>
public sealed class EmailOptions
{
    public string Host { get; set; } = "";
    public int Port { get; set; } = 587;
    public bool UseTls { get; set; } = true;
    public string User { get; set; } = "";
    public string Password { get; set; } = "";
    public string From { get; set; } = "";
    /// <summary>The address people use to open Patchbay, for the links in emails.</summary>
    public string SiteUrl { get; set; } = "http://localhost:5080";
    public bool IsOn => Host != "" && From != "";
}

public sealed class QueuedEmail
{
    public long Id { get; set; }
    public string ToAddress { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Body { get; set; } = "";
    public int Attempts { get; set; }
}

public sealed class EmailOutbox(Db db, EmailOptions options, TimeProvider clock, ILogger<EmailOutbox> log)
{
    private const int MaxAttempts = 5;

    public async Task SendWaiting(CancellationToken stop = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        foreach (var mail in db.Query<QueuedEmail>("SELECT * FROM outbox WHERE next_try_at <= @now ORDER BY id LIMIT 20", new { now }))
        {
            try
            {
                using var smtp = new SmtpClient(options.Host, options.Port) { EnableSsl = options.UseTls };
                if (options.User != "") smtp.Credentials = new NetworkCredential(options.User, options.Password);
                using var message = new MailMessage(new MailAddress(options.From, "Patchbay"), new MailAddress(mail.ToAddress)) { Subject = mail.Subject, Body = mail.Body };
                await smtp.SendMailAsync(message, stop);
                db.Execute("DELETE FROM outbox WHERE id = @Id", mail);
            }
            catch (Exception e) when (e is SmtpException or IOException or FormatException)
            {
                var attempts = mail.Attempts + 1;
                log.LogWarning("Email {Id} was not sent (try {Attempt} of {Max}): {Reason}", mail.Id, attempts, MaxAttempts, e.Message);
                if (attempts >= MaxAttempts) db.Execute("DELETE FROM outbox WHERE id = @Id", mail);
                // Wait longer after each failure: 2, 4, 8, then 16 minutes.
                else db.Execute("UPDATE outbox SET attempts = @attempts, next_try_at = @next WHERE id = @id",
                    new { id = mail.Id, attempts, next = now.AddMinutes(Math.Pow(2, attempts)) });
            }
        }
    }
}

public sealed class EmailWorker(IServiceScopeFactory scopes, ILogger<EmailWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        try
        {
            while (await timer.WaitForNextTickAsync(stop))
                try
                {
                    using var scope = scopes.CreateScope();
                    await scope.ServiceProvider.GetRequiredService<EmailOutbox>().SendWaiting(stop);
                }
                catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Sending email failed and will try again."); }
        }
        catch (OperationCanceledException) { /* the app is stopping */ }
    }
}
