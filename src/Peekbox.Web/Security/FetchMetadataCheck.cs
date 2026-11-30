namespace Peekbox.Web.Security;

// A request that can change something (not GET, HEAD or OPTIONS) must come from our own pages. The browser says so itself, in
// headers a page on another site cannot set: Sec-Fetch-Site (every browser we support sends it) and Origin. A wrong value is
// a 403. A request with neither header (a script, curl, the payment provider's server) passes, because the anti-forgery token
// is still checked after this and a server-to-server call has no cookie to abuse. This is a second lock on the anti-forgery
// token, not a replacement for it. .NET 11 has a built-in check of the same headers; when the project moves there this class
// can go (docs/decisions.md, 2026-11-30).
public sealed class FetchMetadataCheck(RequestDelegate next)
{
    public const string Refusal = "Yêu cầu này không đến từ trang của Peekbox, nên chưa được thực hiện.";

    public Task Invoke(HttpContext context)
    {
        var request = context.Request;
        if (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method) || HttpMethods.IsOptions(request.Method) || IsOurs(request))
        {
            return next(context);
        }

        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        context.Response.ContentType = "text/plain; charset=utf-8";
        return context.Response.WriteAsync(Refusal);
    }

    // Sec-Fetch-Site decides when it is there: "same-origin", or "none" (the person typed it or used a bookmark); "same-site"
    // (another subdomain) and "cross-site" are not ours. Without it, a present Origin must name this host ("null", sent by
    // sandboxed frames, never matches). Scheme and port are not compared: behind the proxy the app does not always know them.
    private static bool IsOurs(HttpRequest request)
    {
        var site = request.Headers["Sec-Fetch-Site"].ToString();
        if (site.Length > 0)
        {
            return site is "same-origin" or "none";
        }

        var origin = request.Headers.Origin.ToString();
        if (origin.Length == 0)
        {
            return true;
        }

        return Uri.TryCreate(origin, UriKind.Absolute, out var uri)
            && string.Equals(uri.Authority, request.Host.Value, StringComparison.OrdinalIgnoreCase);
    }
}
