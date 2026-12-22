using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Peekbox.Web.Navigation;
using Peekbox.Web.Services;

namespace Peekbox.Tests;

// What a visitor sees when something unexpected breaks (Production only; Development shows the framework's details). The break is
// real: an app whose database cannot be reached, and a visitor with a hamper cookie, so the header's cart link would ask the
// database again inside the error page.
[Collection(DatabaseCollection.Name)]
public class ErrorPageTests(PeekboxFixture fixture)
{
    private WebApplicationFactory<Program> Broken() => fixture.Factory.WithWebHostBuilder(builder => builder
        .UseEnvironment("Production")
        .UseSetting("ConnectionStrings:Default", "Host=127.0.0.1;Port=1;Username=x;Password=x;Database=x;Timeout=1;Command Timeout=1"));

    private static async Task<(HttpResponseMessage Response, string Html)> BreakAsync(HttpClient client)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, SiteLinks.BuilderPath);
        request.Headers.Add("Cookie", $"{HamperCookie.Name}={new string('A', 43)}");
        var response = await client.SendAsync(request);
        return (response, WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()));
    }

    [Fact]
    public async Task A_visitor_with_a_hamper_still_gets_the_whole_error_page_when_the_database_is_down()
    {
        await using var broken = Broken();

        var (response, html) = await BreakAsync(fixture.Client(broken));

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Contains("Có lỗi ở phía chúng tôi", html);
        Assert.Single(Regex.Matches(html, "<h1[ >]"));
        Assert.Contains("Về trang chủ", html);
        Assert.Contains("</html>", html);   // the layout was made to the end, header and footer included
    }

    [Fact]
    public async Task The_error_page_shows_a_code_the_owner_can_find_in_the_log()
    {
        await using var broken = Broken();

        var (_, html) = await BreakAsync(fixture.Client(broken));

        // The request id (Kestrel's looks like "0HNQERSTPR3HP:00000001"): the log line of the error carries the same RequestId
        // (Logging:Console:IncludeScopes, checked below).
        Assert.Matches(@"Mã sự cố: <code data-trace-id>\S{6,}</code>\. Đọc mã này", WebUtility.HtmlDecode(html));
    }

    [Fact]
    public async Task Two_errors_show_two_different_codes()
    {
        await using var broken = Broken();
        var client = fixture.Client(broken);

        var first = Regex.Match((await BreakAsync(client)).Html, @"data-trace-id>([^<]+)").Groups[1].Value;
        var second = Regex.Match((await BreakAsync(client)).Html, @"data-trace-id>([^<]+)").Groups[1].Value;

        Assert.NotEqual(first, second);
    }

    [Fact]
    public async Task The_error_address_opened_directly_is_a_404_not_a_page_that_claims_an_error()
    {
        await using var production = fixture.Factory.WithWebHostBuilder(builder => builder.UseEnvironment("Production"));

        var response = await fixture.Client(production).GetAsync(SiteLinks.ErrorPath, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public void The_console_log_carries_the_request_id_with_every_line()
    {
        var settings = File.ReadAllText(Path.Combine(RepoRoot.Path, "src", "Peekbox.Web", "appsettings.json"));

        Assert.Matches(@"""Console"":\s*\{\s*""IncludeScopes"":\s*true", settings);
    }
}
