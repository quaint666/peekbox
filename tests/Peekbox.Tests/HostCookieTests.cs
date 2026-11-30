using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Peekbox.Web.Security;

namespace Peekbox.Tests;

// Every cookie the site sets starts with "__Host-" and is Secure with Path=/ and no Domain (Security/CookieNames.cs). The admin's
// cookie (AdminSignInTests) and the hamper's (BuilderSavingTests) have their own tests; these are the framework's two, and a rule
// over every page. They run as Production on an https address, as the site runs when it is live: in Development the anti-forgery
// cookie is the framework's own, because the system refuses "Secure always" on plain http (Program.cs).
[Collection(DatabaseCollection.Name)]
public class HostCookieTests(PeekboxFixture fixture)
{
    private WebApplicationFactory<Program> Production() => fixture.Factory.WithWebHostBuilder(builder => builder.UseEnvironment("Production"));

    private Visitor VisitorOn(WebApplicationFactory<Program> production) => new(fixture.Client(production));

    private static void AssertHostCookie(string line)
    {
        var lower = line.ToLowerInvariant();
        Assert.StartsWith("__host-", lower, StringComparison.Ordinal);
        Assert.Contains("; secure", lower);
        Assert.Contains("; path=/", lower);
        Assert.DoesNotContain("domain=", lower);
    }

    [Fact]
    public async Task The_anti_forgery_cookie_is_a_host_cookie()
    {
        await using var production = Production();
        var visitor = VisitorOn(production);

        await visitor.PageAsync("/builder");

        AssertHostCookie(Assert.Single(visitor.LastSetCookies, c => c.StartsWith(CookieNames.Antiforgery + "=", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task The_temp_data_cookie_is_set_up_as_a_host_cookie()
    {
        // TempData only sets its cookie when a page writes to it, so the setting is read instead of the header.
        await using var production = Production();
        var options = production.Services.GetRequiredService<IOptions<CookieTempDataProviderOptions>>().Value;

        Assert.Equal(CookieNames.TempData, options.Cookie.Name);
        Assert.Equal(CookieSecurePolicy.Always, options.Cookie.SecurePolicy);
        Assert.Equal("/", options.Cookie.Path);
        Assert.Null(options.Cookie.Domain);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/builder")]
    [InlineData("/cart")]
    [InlineData("/track")]
    [InlineData("/admin/login")]
    public async Task No_page_sets_a_cookie_that_is_not_a_host_cookie(string path)
    {
        await using var production = Production();
        var visitor = VisitorOn(production);

        await visitor.GetAsync(path);

        foreach (var line in visitor.LastSetCookies)
        {
            AssertHostCookie(line);
        }
    }

    [Fact]
    public async Task A_form_page_on_plain_http_in_Production_stops_with_a_500_not_with_a_cookie_the_browser_would_drop()
    {
        // The proxy's X-Forwarded-Proto makes the request https (ForwardedHeaders:Hops); without it the framework refuses.
        // This pins that behaviour so a deploy that forgets the setting is seen at once (the startup warning comes later).
        await using var production = Production();
        var visitor = new Visitor(production.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = false }));

        var response = await visitor.GetAsync("/builder");

        Assert.Equal(System.Net.HttpStatusCode.InternalServerError, response.StatusCode);
    }
}
