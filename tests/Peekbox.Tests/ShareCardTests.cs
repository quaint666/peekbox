using System.Net;
using System.Text.RegularExpressions;

namespace Peekbox.Tests;

// The card shown when a link is pasted into Zalo or Facebook (wave 5): every page that has one carries the same five tags, from one partial,
// with an absolute address and a picture that is a real file.
[Collection(DatabaseCollection.Name)]
public class ShareCardTests(PeekboxFixture fixture)
{
    private static string Tag(string html, string key) =>
        WebUtility.HtmlDecode(Regex.Match(html, $@"<meta (?:property|name)=""{Regex.Escape(key)}"" content=""([^""]*)"">").Groups[1].Value);

    public static TheoryData<string, string> Pages => new()
    {
        { "/items/tra-sen", "Trà sen · Peekbox" },
        { "/hop/an-khang", "Hộp An Khang · Peekbox" },
        { "/dip/tet", "Hộp quà Tết · Peekbox" },
        { "/blog/chon-hop-qua-tet-theo-ngan-sach", "" },   // the title is the post's own: checked against the page's <h1> below
    };

    [Theory]
    [MemberData(nameof(Pages))]
    public async Task Every_page_with_a_share_card_carries_the_same_tags_with_an_absolute_address_and_a_real_picture(string path, string title)
    {
        var html = await new Visitor(fixture.Client()).PageAsync(path);

        Assert.Equal("website", Tag(html, "og:type"));
        Assert.EndsWith(" · Peekbox", Tag(html, "og:title"));
        if (title.Length > 0)
        {
            Assert.Equal(title, Tag(html, "og:title"));
        }

        Assert.False(string.IsNullOrWhiteSpace(Tag(html, "og:description")));
        Assert.Equal($"https://localhost{path}", Tag(html, "og:url"));                    // no query, no "from": one address per page
        Assert.Equal("summary_large_image", Tag(html, "twitter:card"));
        var image = Tag(html, "og:image");
        Assert.StartsWith("https://localhost/images/", image);
        var file = Path.Combine(RepoRoot.WebProject, "wwwroot", image["https://localhost/".Length..].Split('?')[0]);
        Assert.True(File.Exists(file), $"{path}: {image} is not a file the site serves");
        Assert.Single(Regex.Matches(html, @"<meta property=""og:title"""));                // one card, not two
    }

    [Fact]
    public async Task A_blog_posts_card_says_the_posts_title_and_excerpt_and_shows_its_cover()
    {
        var html = await new Visitor(fixture.Client()).PageAsync("/blog/chon-hop-qua-tet-theo-ngan-sach");
        var h1 = WebUtility.HtmlDecode(Regex.Match(html, @"<h1[^>]*>\s*([^<]+?)\s*</h1>").Groups[1].Value);

        Assert.Equal($"{h1} · Peekbox", Tag(html, "og:title"));
        Assert.Equal("https://localhost/images/blog/chon-hop-qua-tet-theo-ngan-sach.webp", Tag(html, "og:image"));
    }

    [Fact]
    public async Task The_hampers_card_has_no_from_in_its_address_even_when_the_page_was_opened_from_an_occasion()
    {
        var html = await new Visitor(fixture.Client()).PageAsync("/hop/an-khang?from=tet");
        Assert.Equal("https://localhost/hop/an-khang", Tag(html, "og:url"));
    }
}
