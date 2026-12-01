namespace Peekbox.Web.Services.ZaloPay;

// How a ZaloPay payment is made: "StandIn" (the default: no money moves and the order is marked paid at once, so development
// and the tests need no keys) or "ZaloPay" (the real thing, against ZaloPay's sandbox; decision 2026-11-30). Setting
// Payment:Mode.
public enum PaymentMode { StandIn, ZaloPay }

// What ZaloPay needs to be called: the address of its API, our app id and the two keys. The values come from the environment
// (ZaloPay__AppId, ZaloPay__Key1, ZaloPay__Key2, ZaloPay__Endpoint); the keys are secrets and are never written to a log or an error.
// The keys are not printed by ToString either.
public sealed record ZaloPayOptions(string Endpoint, long AppId, string Key1, string Key2)
{
    public override string ToString() => $"ZaloPayOptions {{ Endpoint = {Endpoint}, AppId = {AppId}, Key1 = ***, Key2 = *** }}";
}

// The payment settings, read once at start so a wrong value stops the site at once, not at the first checkout. A message names
// the setting and the reason, never the value.
public sealed class PaymentSettings
{
    // How long an unpaid ZaloPay order is held before it is cancelled and its items go back to stock (decision 2026-11-30:
    // 30 minutes; setting Payment:UnpaidHoldMinutes, 5 to 1440). Also the time ZaloPay keeps the payment link open.
    public const int DefaultHoldMinutes = 30;

    private PaymentSettings(PaymentMode mode, ZaloPayOptions? zaloPay, TimeSpan hold)
    {
        Mode = mode;
        ZaloPay = zaloPay;
        UnpaidHold = hold;
    }

    public TimeSpan UnpaidHold { get; }

    public PaymentMode Mode { get; }

    // Set exactly when Mode is ZaloPay.
    public ZaloPayOptions? ZaloPay { get; }

    public bool UsesZaloPay => Mode == PaymentMode.ZaloPay;

    // The tests build their own.
    public static PaymentSettings StandIn { get; } = new(PaymentMode.StandIn, null, TimeSpan.FromMinutes(DefaultHoldMinutes));

    public static PaymentSettings For(ZaloPayOptions options, int holdMinutes = DefaultHoldMinutes) =>
        new(PaymentMode.ZaloPay, options, TimeSpan.FromMinutes(holdMinutes));

    public static PaymentSettings FromConfiguration(IConfiguration configuration)
    {
        var raw = configuration["Payment:Mode"]?.Trim();
        var holdText = configuration["Payment:UnpaidHoldMinutes"]?.Trim();
        var holdMinutes = DefaultHoldMinutes;
        if (!string.IsNullOrEmpty(holdText)
            && (!int.TryParse(holdText, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out holdMinutes) || holdMinutes is < 5 or > 1440))
        {
            throw new InvalidOperationException("Payment:UnpaidHoldMinutes must be a whole number of minutes from 5 to 1440.");
        }

        if (string.IsNullOrEmpty(raw) || raw.Equals(nameof(PaymentMode.StandIn), StringComparison.OrdinalIgnoreCase))
        {
            return new PaymentSettings(PaymentMode.StandIn, null, TimeSpan.FromMinutes(holdMinutes));
        }

        if (!raw.Equals(nameof(PaymentMode.ZaloPay), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Payment:Mode must be StandIn or ZaloPay.");
        }

        var problems = new List<string>();
        var endpoint = configuration["ZaloPay:Endpoint"]?.Trim() ?? "";
        if (endpoint.Length == 0)
        {
            problems.Add("ZaloPay:Endpoint is missing");
        }
        else if (EndpointProblem(endpoint) is { } why)
        {
            problems.Add($"ZaloPay:Endpoint {why}");
        }

        var appIdText = configuration["ZaloPay:AppId"]?.Trim() ?? "";
        long appId = 0;
        if (appIdText.Length == 0)
        {
            problems.Add("ZaloPay:AppId is missing");
        }
        else if (!long.TryParse(appIdText, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out appId) || appId <= 0)
        {
            problems.Add("ZaloPay:AppId must be a number");
        }

        var key1 = configuration["ZaloPay:Key1"]?.Trim() ?? "";
        var key2 = configuration["ZaloPay:Key2"]?.Trim() ?? "";
        if (key1.Length == 0)
        {
            problems.Add("ZaloPay:Key1 is missing");
        }

        if (key2.Length == 0)
        {
            problems.Add("ZaloPay:Key2 is missing");
        }

        // The callback address ZaloPay calls is built from the public address of the site, so ZaloPay mode needs it, and it
        // cannot be localhost (ZaloPay's servers call it from outside).
        var site = configuration["Site:BaseUrl"]?.Trim() ?? "";
        if (site.Length == 0)
        {
            problems.Add("Site:BaseUrl is missing (the callback address is built from it)");
        }
        else if (Uri.TryCreate(site, UriKind.Absolute, out var siteUri) && siteUri.IsLoopback)
        {
            problems.Add("Site:BaseUrl is localhost, which ZaloPay cannot call back");
        }

        if (problems.Count > 0)
        {
            throw new InvalidOperationException("Payment:Mode is ZaloPay, but " + string.Join("; ", problems) + ".");
        }

        return new PaymentSettings(PaymentMode.ZaloPay, new ZaloPayOptions(endpoint.TrimEnd('/'), appId, key1, key2), TimeSpan.FromMinutes(holdMinutes));
    }

    // The address is joined with a path ("/v2/create"), so it must be a bare origin: https, or http only for localhost (a fake
    // ZaloPay in a test). A path or a query would send every call to the wrong place.
    private static string? EndpointProblem(string value)
    {
        if (value.Any(char.IsWhiteSpace))
        {
            return "must not contain spaces";
        }

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri))
        {
            return "is not an absolute address (https://host)";
        }

        if (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback))
        {
            return "must start with https:// (http:// only for localhost)";
        }

        if (uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0)
        {
            return "must not contain a user name, a query or a fragment";
        }

        return uri.AbsolutePath == "/" ? null : "must have no path";
    }
}
