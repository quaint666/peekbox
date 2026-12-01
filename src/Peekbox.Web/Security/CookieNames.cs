namespace Peekbox.Web.Security;

// The names of the framework's cookies. Every cookie of the site starts with "__Host-" (the anti-forgery one outside Development,
// see Program.cs), which makes the browser insist on
// Secure, Path=/ and no Domain: another subdomain cannot plant or overwrite one. The site's own cookie is
// HamperCookie.Name. Program.cs and AdminSignInExtensions give these names to the framework, and the tests read them here.
public static class CookieNames
{
    public const string Admin = "__Host-Peekbox.Admin";

    public const string Antiforgery = "__Host-Peekbox.Antiforgery";

    public const string TempData = "__Host-Peekbox.TempData";
}
