using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Peekbox.Tests;

// What a page says about itself to a browser and a search engine (wave 6): its one address, the colour of the browser bar, and the
// icons for a tab, a bookmark and a phone's home screen.
[Collection(DatabaseCollection.Name)]
public class HeadTagsTests(PeekboxFixture fixture)
{
    private static string Canonical(string html) => Regex.Match(html, "<link rel=\"canonical\" href=\"([^\"]*)\">").Groups[1].Value;

    [Fact]
    public async Task A_page_names_its_own_address_without_the_query()
    {
        var home = await fixture.Client().GetStringAsync("/", TestContext.Current.CancellationToken);
        var item = await fixture.Client().GetStringAsync("/items/tra-sen?utm_source=zalo&x=1", TestContext.Current.CancellationToken);

        Assert.Equal("https://localhost/", Canonical(home));
        Assert.Equal("https://localhost/items/tra-sen", Canonical(item));
        Assert.Single(Regex.Matches(item, "rel=\"canonical\""));
    }

    [Fact]
    public async Task With_Site_BaseUrl_set_the_canonical_address_uses_it_whatever_the_host_header_says()
    {
        await using var factory = fixture.Factory.WithWebHostBuilder(b => b.UseSetting("Site:BaseUrl", "https://shop.example"));

        var html = await fixture.Client(factory).GetStringAsync("/items/tra-sen", TestContext.Current.CancellationToken);

        Assert.Equal("https://shop.example/items/tra-sen", Canonical(html));
    }

    [Theory]
    [InlineData("/cart")]
    [InlineData("/track")]
    public async Task A_page_that_is_not_for_a_search_result_has_noindex_and_no_canonical(string path)
    {
        var html = await fixture.Client().GetStringAsync(path, TestContext.Current.CancellationToken);

        Assert.Contains("<meta name=\"robots\" content=\"noindex\">", html);
        Assert.DoesNotContain("rel=\"canonical\"", html);
    }

    [Fact]
    public async Task The_browser_bar_has_a_colour_for_light_and_for_dark_and_the_icons_are_linked()
    {
        var html = await fixture.Client().GetStringAsync("/", TestContext.Current.CancellationToken);

        Assert.Contains("<meta name=\"theme-color\" content=\"#F7F5EF\" media=\"(prefers-color-scheme: light)\">", html);
        Assert.Contains("<meta name=\"theme-color\" content=\"#121513\" media=\"(prefers-color-scheme: dark)\">", html);
        Assert.Contains("<link rel=\"icon\" href=\"/favicon.ico\" sizes=\"48x48\">", html);
        Assert.Matches("<link rel=\"apple-touch-icon\" href=\"/images/apple-touch-icon[^\"]*\\.png[^\"]*\">", html);
    }

    [Fact]
    public async Task The_favicon_address_every_browser_asks_for_answers_with_an_icon_and_the_touch_icon_is_a_180_px_png()
    {
        var ico = await fixture.Client().GetAsync("/favicon.ico", TestContext.Current.CancellationToken);
        var bytes = await ico.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, ico.StatusCode);
        Assert.Equal([0, 0, 1, 0], bytes[..4]);   // an ICO file: reserved 0, type 1 (icon)

        var href = Regex.Match(await fixture.Client().GetStringAsync("/", TestContext.Current.CancellationToken), "rel=\"apple-touch-icon\" href=\"([^\"]*)\"").Groups[1].Value;
        var png = await (await fixture.Client().GetAsync(href, TestContext.Current.CancellationToken)).Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken);
        Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G'], png[..4]);
        Assert.Equal((180, 180), (ReadInt(png, 16), ReadInt(png, 20)));   // the width and height in the IHDR chunk
    }

    private static int ReadInt(byte[] bytes, int at) => (bytes[at] << 24) | (bytes[at + 1] << 16) | (bytes[at + 2] << 8) | bytes[at + 3];
}
