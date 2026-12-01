using System.Net;
using System.Xml.Linq;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Peekbox.Web.Content;

namespace Peekbox.Tests;

// robots.txt and sitemap.xml (wave 6): what a search engine is told, and that the sitemap never lists a page that does not open.
[Collection(DatabaseCollection.Name)]
public class SiteIndexTests(PeekboxFixture fixture)
{
    private static readonly XNamespace Ns = "http://www.sitemaps.org/schemas/sitemap/0.9";

    private async Task<List<string>> LocsAsync(WebApplicationFactory<Program>? factory = null)
    {
        var xml = await fixture.Client(factory).GetStringAsync("/sitemap.xml");
        return XDocument.Parse(xml).Root!.Elements(Ns + "url").Select(u => u.Element(Ns + "loc")!.Value).ToList();
    }

    [Fact]
    public async Task Robots_allows_everything_and_names_the_sitemap()
    {
        var response = await fixture.Client().GetAsync("/robots.txt", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/plain", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal("User-agent: *\nAllow: /\n\nSitemap: https://localhost/sitemap.xml\n", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(HttpStatusCode.OK, (await fixture.Client().SendAsync(new HttpRequestMessage(HttpMethod.Head, "/robots.txt"), TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task The_sitemap_is_xml_with_one_absolute_address_for_each_page_worth_a_result()
    {
        var response = await fixture.Client().GetAsync("/sitemap.xml", TestContext.Current.CancellationToken);
        Assert.Equal("application/xml", response.Content.Headers.ContentType!.MediaType);

        var locs = await LocsAsync();
        var items = await fixture.WithDbAsync(db => db.Products.AsNoTracking().Select(p => p.Slug).ToListAsync());
        var hampers = await fixture.WithDbAsync(db => db.ReadyHampers.AsNoTracking().Select(h => h.Slug).ToListAsync());
        var occasions = await fixture.WithDbAsync(db => db.Occasions.AsNoTracking().Select(o => o.Id).ToListAsync());

        foreach (var page in new[] { "/", "/builder", "/about", "/legal", "/blog" })
        {
            Assert.Contains("https://localhost" + page, locs);
        }

        Assert.All(items, slug => Assert.Contains($"https://localhost/items/{slug}", locs));
        Assert.All(hampers, slug => Assert.Contains($"https://localhost/hop/{slug}", locs));
        Assert.All(occasions, id => Assert.Contains($"https://localhost/dip/{id}", locs));
        var posts = fixture.Factory.Services.GetRequiredService<BlogPosts>().All;
        Assert.All(posts, post => Assert.Contains($"https://localhost/blog/{post.Slug}", locs));
        Assert.Equal(5 + items.Count + hampers.Count + occasions.Count + posts.Count, locs.Count);   // nothing else
        Assert.Equal(locs.Count, locs.Distinct().Count());
    }

    [Fact]
    public async Task The_sitemap_never_lists_a_page_that_is_not_for_a_search_result()
    {
        var locs = await LocsAsync();

        foreach (var hidden in new[] { "/cart", "/checkout", "/orders", "/track", "/admin", "/api", "/builder/review", "/healthz" })
        {
            Assert.DoesNotContain(locs, loc => loc.Contains(hidden, StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task Every_address_in_the_sitemap_opens()
    {
        var client = fixture.Client();
        var failed = new List<string>();
        foreach (var loc in await LocsAsync())
        {
            var status = (await client.GetAsync(new Uri(loc).PathAndQuery, TestContext.Current.CancellationToken)).StatusCode;
            if (status != HttpStatusCode.OK)
            {
                failed.Add($"{loc} -> {(int)status}");
            }
        }

        Assert.True(failed.Count == 0, string.Join("; ", failed));
    }

    [Fact]
    public async Task With_Site_BaseUrl_set_both_files_use_it()
    {
        await using var factory = fixture.Factory.WithWebHostBuilder(b => b.UseSetting("Site:BaseUrl", "https://shop.example"));

        Assert.All(await LocsAsync(factory), loc => Assert.StartsWith("https://shop.example/", loc));
        Assert.Contains("Sitemap: https://shop.example/sitemap.xml", await fixture.Client(factory).GetStringAsync("/robots.txt", TestContext.Current.CancellationToken));
    }
}
