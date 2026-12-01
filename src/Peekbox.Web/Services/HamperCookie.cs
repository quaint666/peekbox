namespace Peekbox.Web.Services;

// The cookie that holds a visitor's hamper token: its name, how long it lasts, how it is read and how it is written,
// in one place. It holds only a long random code (SecretToken); the hamper itself is in the database.
public static class HamperCookie
{
    public const string Name = "__Host-peekbox_hamper";   // "__Host-": Secure, Path=/ and no Domain are required by the browser (Security/CookieNames.cs)

    // 180 days from the visitor's last change to the box: every action that changes the box writes the cookie again
    // (Save, "Dùng hộp này", an amount, the packaging, "Xóa hộp"), so the time starts over each time. The privacy policy
    // tells visitors this number (content/legal/privacy.vi.md), and HamperRetention keeps a row a little longer than it.
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(180);

    // The token the browser sent, or null. Not checked here: HamperService and OrderService check every token they use.
    public static string? Read(HttpRequest request) => request.Cookies[Name];

    // Scripts cannot read it (HttpOnly) and other sites' forms do not send it (Lax). Secure always, as the "__Host-" name
    // requires: a browser refuses it over plain http (except on localhost in Chromium and Firefox; run the "https" profile
    // for Safari). Behind the proxy that ends HTTPS the site needs no flag of its own, the cookie is just marked Secure.
    public static void Write(HttpResponse response, string token) => response.Cookies.Append(Name, token, new CookieOptions
    {
        HttpOnly = true,
        SameSite = SameSiteMode.Lax,
        Secure = true,
        Path = "/",
        MaxAge = Lifetime,
        IsEssential = true,   // no consent banner: it only holds a random code
    });
}
