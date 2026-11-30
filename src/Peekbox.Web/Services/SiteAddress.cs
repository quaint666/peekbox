namespace Peekbox.Web.Services;

// The public address of the site, "https://shop.example" with no path (setting Site:BaseUrl). Addresses that leave the site
// (the shared link and its preview, the link in the confirmation email) are built from it. Without the setting they are built
// from the address the visitor used, which is right behind a proxy that passes the Host header on, and wrong when it does not.
public sealed class SiteAddress
{
    private SiteAddress(string? baseUrl) => BaseUrl = baseUrl;

    // Null when the setting is empty.
    public string? BaseUrl { get; }

    public static SiteAddress FromConfiguration(IConfiguration configuration)
    {
        var raw = configuration["Site:BaseUrl"]?.Trim();
        if (string.IsNullOrEmpty(raw))
        {
            return new SiteAddress(null);
        }

        if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https")
            || uri.AbsolutePath != "/"
            || uri.Query.Length > 0
            || uri.Fragment.Length > 0
            || uri.UserInfo.Length > 0)
        {
            throw new InvalidOperationException("Site:BaseUrl must be an http or https address with no path, such as https://shop.example (not \"" + raw + "\").");
        }

        return new SiteAddress(uri.GetLeftPart(UriPartial.Authority));
    }

    public string Origin(HttpRequest request) => BaseUrl ?? $"{request.Scheme}://{request.Host}";
}
