namespace Peekbox.Web.Services.Email;

// How email leaves the site (decision 2026-12-01): "log" (the default: nothing leaves the server, see LogEmailSender) or "send"
// (through Resend's HTTP API). It fails closed, as Bloomy's does: only the exact word "send", with a key and a from address, sends.
// Anything else logs, and StartupWarnings says why. The key is a secret (Email__ResendApiKey): it is never written to a log, an
// error or ToString.
public sealed record EmailSettings(bool Send, string ApiKey, string From, string? ShopNotificationTo, bool LogBody)
{
    public static EmailSettings Log { get; } = new(false, "", "", null, false);

    public static EmailSettings FromConfiguration(IConfiguration configuration)
    {
        var apiKey = configuration["Email:ResendApiKey"]?.Trim() ?? "";
        var from = configuration["Email:From"]?.Trim() ?? "";
        var shop = configuration["Email:ShopNotificationTo"]?.Trim();
        var send = Requested(configuration) && apiKey.Length > 0 && from.Length > 0;
        return new EmailSettings(send, apiKey, from, string.IsNullOrEmpty(shop) ? null : shop, configuration.GetValue<bool>("Email:LogBody"));
    }

    // Whether Email:Mode says "send", whether or not the rest is there.
    public static bool Requested(IConfiguration configuration) =>
        string.Equals(configuration["Email:Mode"]?.Trim(), "send", StringComparison.Ordinal);

    public override string ToString() => $"EmailSettings {{ Send = {Send}, ApiKey = ***, From = {From} }}";
}
