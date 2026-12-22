using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Peekbox.Tests;

// Every page has one address, named on its action (SiteLinks); there is no "{controller}/{action}/{id?}" route.
[Collection(DatabaseCollection.Name)]
public class RoutesTests(PeekboxFixture fixture)
{
    // Written out on purpose: a new page must be added here, so a second address for a page cannot slip in unseen.
    internal static readonly string[] Expected =
    [
        "/ GET,HEAD",
        "/about GET,HEAD",
        "/builder GET,HEAD",
        "/builder POST",
        "/builder/chon-mon GET,HEAD",
        "/builder/packaging POST",
        "/builder/quantity POST",
        "/admin GET",
        "/admin/account GET,HEAD",
        "/admin/account/2fa GET",
        "/admin/account/2fa/disable POST",
        "/admin/account/2fa/enable POST",
        "/admin/account/password POST",
        "/admin/account/sign-out-everywhere POST",
        "/admin/audit GET,HEAD",
        "/admin/cutoffs GET,HEAD",
        "/admin/cutoffs/day POST",
        "/admin/cutoffs/day/delete POST",
        "/admin/cutoffs/rule POST",
        "/admin/campaigns GET,HEAD",
        "/admin/campaigns/{id:int}/delete POST",
        "/admin/campaigns/{id:int}/save POST",
        "/admin/coupons GET,HEAD",
        "/admin/coupons/{id:int}/save POST",
        "/admin/delivery GET,HEAD",
        "/admin/denied GET",
        "/admin/login GET,HEAD",
        "/admin/login POST",
        "/admin/login/code POST",
        "/admin/logout POST",
        "/admin/items GET,HEAD",
        "/admin/items/export.csv GET",
        "/admin/items/import GET,HEAD",
        "/admin/items/import POST",
        "/admin/items/import/apply POST",
        "/admin/items/{id:int}/save POST",
        "/admin/reviews GET,HEAD",
        "/admin/reviews/{id:int}/decide POST",
        "/admin/settings GET,HEAD",
        "/admin/stats GET,HEAD",
        "/admin/settings POST",
        "/admin/users GET,HEAD",
        "/admin/users/{id:int}/2fa-off POST",
        "/admin/users/{id:int}/password POST",
        "/admin/users/{id:int}/save POST",
        "/admin/orders GET,HEAD",
        "/admin/orders/{id:int}/refunded POST",
        "/admin/orders/{id:int}/reverify POST",
        "/admin/orders/{id:int}/save POST",
        "/api/payments/zalopay/ipn POST",
        "/blog GET,HEAD",
        "/blog/{slug} GET,HEAD",
        "/builder/review GET,HEAD",
        "/builder/review/bo-mon-het-han POST",
        "/cart GET,HEAD",
        "/cart/add POST",
        "/cart/clear POST",
        "/cart/coupon POST",
        "/cart/coupon/remove POST",
        "/checkout GET,HEAD",
        "/checkout POST",
        "/checkout/soldout GET",
            "/dip/dung-hop POST",
            "/dip/{id} GET,HEAD",
        "/error any",
        "/hop/{slug} GET,HEAD",
        "/items/{slug} GET,HEAD",
        "/items/{slug}/review POST",
        "/not-found any",
        "/legal GET,HEAD",
        "/orders/{token} GET,HEAD",
        "/orders/{token}/again POST",
        "/orders/{token}/delivery.ics GET",
        "/orders/{token}/payment GET,HEAD",
        "/orders/{token}/payment/cash POST",
        "/orders/{token}/payment/retry POST",
        "/orders/{token}/payment/start POST",
        "/orders/{token}/payment/verify POST",
        "/track GET,HEAD",
        "/track POST",
    ];

    // Whether one of the addresses above takes this method. Used by the well-formed check on every page, so a form
    // that sends to a mistyped or moved address fails a test.
    internal static bool Answers(string path, string method) => Expected.Any(e =>
    {
        var (pattern, methods) = (e[..e.IndexOf(' ')], e[(e.IndexOf(' ') + 1)..]);
        var matches = System.Text.RegularExpressions.Regex.IsMatch(path, "^" + System.Text.RegularExpressions.Regex.Replace(pattern, @"\{[^}]+\}", "[^/]+") + "$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return matches && (methods == "any" || methods.Split(',').Contains(method));
    });

    [Fact]
    public void The_app_has_exactly_these_addresses()
    {
        // One endpoint per [HttpGet] and [HttpHead]: grouped by the C# method, so "GET,HEAD" is one address of one action.
        var routes = fixture.Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Select(e => (Endpoint: e, Action: e.Metadata.GetMetadata<Microsoft.AspNetCore.Mvc.Controllers.ControllerActionDescriptor>()))
            .Where(e => e.Action is not null)
            .GroupBy(e => (Pattern: "/" + e.Endpoint.RoutePattern.RawText!.TrimStart('/'), e.Action!.MethodInfo))
            .Select(g => g.Key.Pattern + " " + (g.Any(e => e.Endpoint.Metadata.GetMetadata<HttpMethodMetadata>() is null)
                ? "any"
                : string.Join(",", g.SelectMany(e => e.Endpoint.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods).Order(StringComparer.Ordinal))))
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Equal(Expected.Order(StringComparer.Ordinal), routes);
    }

    // What the old default route used to answer as well (a 200 for each).
    [Theory]
    [InlineData("/Home/Index")]
    [InlineData("/Home/Error")]
    [InlineData("/Track/Index")]
    [InlineData("/track/index/123")]
    [InlineData("/Cart/Index/x")]
    public async Task An_address_of_the_old_default_route_is_a_404(string path)
    {
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.Client().GetAsync(path, TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task The_error_page_opened_directly_is_a_404()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.Client().GetAsync("/error", TestContext.Current.CancellationToken)).StatusCode);
    }

    // Production, with a database that cannot be reached: the item page fails, and the visitor gets our page, not the
    // framework's details and not a blank page.
    [Fact]
    public async Task An_unexpected_error_shows_the_error_page_in_production()
    {
        await using var broken = fixture.Factory.WithWebHostBuilder(builder => builder
            .UseEnvironment("Production")
            .UseSetting("ConnectionStrings:Default", "Host=127.0.0.1;Port=1;Database=none;Username=none;Password=none;Timeout=2"));

        var response = await fixture.Client(broken).GetAsync("/items/tra-sen", TestContext.Current.CancellationToken);
        var html = System.Net.WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Contains("<h1 class=\"not-found__title\" id=\"not-found-title\">Có lỗi ở phía chúng tôi</h1>", html);
        Assert.DoesNotContain("Npgsql", html);
    }
}
