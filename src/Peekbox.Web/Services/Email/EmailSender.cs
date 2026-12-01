namespace Peekbox.Web.Services.Email;

// One email, as plain text. The idempotency key (the order's number and the kind of email) lets a provider drop a repeat.
public sealed record EmailMessage(string To, string Subject, string Body, string? IdempotencyKey = null);

// Sends an email (F61). The site only knows this one method, so a real sender (SMTP or a provider's API) can replace the
// stand-in later by changing what is registered in Program.cs, with nothing else touched.
public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default);
}

// The stand-in (decisions 2026-11-22 and 2026-11-30): nothing leaves the server. With Email:LogBody on, the email is written to
// the application log, so it can be read on staging and in a terminal; the log then holds the buyer's name, address and email.
// With it off (the default; a real shop) the log says only that an email was held back, its subject and the domain of the
// address, so no personal data is kept in a log file. A real sender must not log the body either.
public sealed class LogEmailSender(ILogger<LogEmailSender> logger, bool logBody) : IEmailSender
{
    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        if (logBody)
        {
            logger.LogInformation("Email (stand-in, not sent) to {To}: {Subject}\n{Body}", message.To, message.Subject, message.Body);
        }
        else
        {
            logger.LogInformation("Email (stand-in, not sent) to an address at {Domain}: {Subject}. The text is not logged (Email:LogBody is off).", DomainOf(message.To), message.Subject);
        }

        return Task.CompletedTask;
    }

    private static string DomainOf(string address)
    {
        var at = address.LastIndexOf('@');
        return at >= 0 && at < address.Length - 1 ? address[(at + 1)..] : "(no domain)";
    }
}
