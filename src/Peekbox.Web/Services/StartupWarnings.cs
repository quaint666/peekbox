using Peekbox.Web.Services.Email;

namespace Peekbox.Web.Services;

// What is left at its development value when the site starts as anything but Development. Each is written to the log once, as a
// warning, so a deploy that forgot a setting says so in the first lines of the log. None of them stops the app, except where
// the framework itself does (a Production app that sees plain http fails on its form pages, see Program.cs).
public static class StartupWarnings
{
    public static IReadOnlyList<string> Find(IConfiguration configuration, IHostEnvironment environment)
    {
        var warnings = new List<string>();
        if (environment.IsDevelopment())
        {
            return warnings;
        }

        if (string.IsNullOrWhiteSpace(configuration["Site:BaseUrl"]))
        {
            warnings.Add("Site:BaseUrl is not set: the shared link and the link in the confirmation email are built from the Host header of the request.");
        }

        if ((configuration.GetValue<int?>("ForwardedHeaders:Hops") ?? 0) == 0)
        {
            warnings.Add("ForwardedHeaders:Hops is 0: the app believes no proxy header, so behind a proxy that ends HTTPS it sees plain http and its form pages fail, and every visitor shares one address for the rate limits.");
        }

        var hosts = configuration["AllowedHosts"];
        if (string.IsNullOrWhiteSpace(hosts) || hosts.Trim() == "*")
        {
            warnings.Add("AllowedHosts is \"*\": any Host header is accepted. Set it to the site's host name.");
        }

        if (configuration.GetValue<bool>("Demo:Enabled"))
        {
            warnings.Add("Demo:Enabled is on: the checkout takes no orders.");
        }

        var phone = configuration["Shop:Phone"] ?? "";
        var email = configuration["Shop:Email"] ?? "";
        if (phone.Replace(" ", "") == "0900000001" || email.EndsWith(".example", StringComparison.OrdinalIgnoreCase))
        {
            warnings.Add("Shop:Phone or Shop:Email is still the placeholder (0900 000 001, hello@peekbox.example): visitors are told to call a number that is not the shop's.");
        }

        if (configuration["Payment:Mode"]?.Trim().Equals("ZaloPay", StringComparison.OrdinalIgnoreCase) != true)
        {
            warnings.Add("Payment is a stand-in (Payment:Mode is not ZaloPay): no money moves, and a ZaloPay order is marked paid at once.");
        }

        if (!EmailSettings.FromConfiguration(configuration).Send)
        {
            warnings.Add(EmailSettings.Requested(configuration)
                ? "Email is a stand-in: Email:Mode is send but Email:ResendApiKey or Email:From is missing, so customers get no confirmation email."
                : "Email is a stand-in (Email:Mode is not send): customers get no confirmation email.");
        }

        if (configuration.GetValue<bool>("Email:LogBody"))
        {
            warnings.Add("Email:LogBody is on: the buyers' names, addresses and emails are written to the log.");
        }

        return warnings;
    }
}
