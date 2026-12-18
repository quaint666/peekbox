using System.Net;
using System.Text.RegularExpressions;
using Peekbox.Web.Content;

namespace Peekbox.Tests;

[Collection(DatabaseCollection.Name)]
public class HomePageTests(PeekboxFixture fixture)
{
    private async Task<string> GetHomeAsync()
    {
        var response = await fixture.Factory.CreateClient().GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        // Razor encodes Vietnamese letters as entities; decode them to compare text.
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Home_is_a_Vietnamese_page_with_the_shared_header_and_footer()
    {
        var html = await GetHomeAsync();

        Assert.Contains("<html lang=\"vi\">", html);
        Assert.Contains("<header class=\"site-header\">", html);
        Assert.Contains("<footer class=\"site-footer\">", html);
        var content = HomeContent.Load(HomeContent.FilePath);
        var title = Regex.Match(html, @"<h1 class=""hero__title"">([\s\S]*?)</h1>").Groups[1].Value;
        Assert.Equal(content.TitleLines, Regex.Matches(title, @"<span>([^<]*?)\s*</span>").Select(m => m.Groups[1].Value));
        Assert.Contains(content.Lead, html);
        Assert.DoesNotContain("style=", Regex.Match(html, @"<main[\s\S]*</main>").Value);   // the CSP forbids inline styles
    }

    // Written out on purpose: a test that read home.json would agree with a typo in it.
    [Fact]
    public async Task The_top_shows_one_hamper_open_with_a_numbered_line_and_dot_for_each_item()
    {
        var html = await GetHomeAsync();

        var hero = Regex.Match(html, @"<section class=""hero"">[\s\S]*?</section>").Value;
        Assert.Contains("<h2 class=\"slip__title\">Hộp Ấm Áp</h2>", hero);
        Assert.Equal(["1", "2", "3", "4"], Regex.Matches(hero, @"<span class=""stage__number"">(\d)</span>").Select(m => m.Groups[1].Value));
        Assert.Equal(["1", "2", "3", "4"], Regex.Matches(hero, @"<g class=""stage__dot"" data-hot=""(\d)"">").Select(m => m.Groups[1].Value));
        Assert.Matches(@"<svg x=""30%"" y=""55%""", hero);
        Assert.Contains("href=\"#hop-co-san\">Xem hộp Giáng sinh có sẵn</a>", hero);
    }

    // With no banner on, the season is the one named in home.json (Giáng sinh).
    [Fact]
    public async Task The_season_row_lists_the_seasons_hampers_and_links_to_their_page()
    {
        var html = await GetHomeAsync();

        var section = Regex.Match(html, @"<section class=""home-section occasion--christmas"" id=""hop-co-san""[\s\S]*?</section>").Value;
        Assert.Contains("Hộp Giáng sinh có sẵn</h2>", section);
        Assert.Contains("href=\"/dip/giang-sinh\">Xem tất cả 15 hộp</a>", section);
        Assert.Equal(15, Regex.Matches(section, @"<a class=""home-hamper__link"" href=""/hop/[^""]+").Count);
    }

    [Fact]
    public async Task The_three_commitments_are_buttons_and_the_first_is_chosen()
    {
        var html = await GetHomeAsync();

        Assert.Equal(["true", "false", "false"], Regex.Matches(html, @"data-point=""\d"" aria-pressed=""(\w+)""").Select(m => m.Groups[1].Value));
        Assert.Equal(3, Regex.Matches(html, @"<img class=""commitments__shot[ \w-]*"" data-shot=""\d""").Count);
    }

    // Written out here on purpose (see above). The season's own occasion has its own row, so it has no card. The count is
    // worked out from the hampers in the database (ReadyHampers.SummariesAsync).
    private static readonly (string Accent, string Href, string Chip, string Name, string Photo, string Count)[] Cards =
    [
        ("tet", "/dip/tet", "Mùa Tết 2027", "Tết", "/images/occasions/tet.webp", "25 hộp có sẵn"),
        ("valentine", "/dip/valentine", "Ngày Valentine", "Valentine", "/images/occasions/valentine.webp", "15 hộp có sẵn"),
        ("women", "/dip/phu-nu", "Ngày Phụ nữ", "8/3 và 20/10", "/images/occasions/8-3.webp", "15 hộp có sẵn"),
        ("midautumn", "/dip/trung-thu", "Tết Trung thu", "Trung thu", "/images/occasions/trung-thu.webp", "15 hộp có sẵn"),
        ("teachers", "/dip/20-11", "Ngày Nhà giáo Việt Nam", "20/11", "/images/occasions/20-11.webp", "15 hộp có sẵn"),
    ];

    [Fact]
    public async Task Each_occasion_card_is_one_link_to_its_page_with_a_decorative_photo_the_chip_the_name_and_the_count()
    {
        var html = await GetHomeAsync();

        var cards = Regex.Matches(html, @"<a class=""occasion occasion--(\w+)"" href=""([^""]+)"">([\s\S]*?)</a>").ToList();
        Assert.Equal(Cards.Select(c => c.Accent), cards.Select(c => c.Groups[1].Value));
        Assert.Equal(Cards.Select(c => c.Href), cards.Select(c => c.Groups[2].Value));
        for (var i = 0; i < cards.Count; i++)
        {
            var card = cards[i].Groups[3].Value;
            var src = Regex.Match(card, @"<img[^>]*\ssrc=""([^""]+)""[^>]*\salt=""""").Groups[1].Value;
            Assert.Equal(Cards[i].Photo, BuilderItemsTests.Unfingerprinted(src));
            Assert.Contains($"<span class=\"occasion__chip\">{Cards[i].Chip}</span>", card);
            Assert.Matches($@"<h3 class=""occasion__name""><span class=""occasion__dot"" aria-hidden=""true""></span>{Regex.Escape(Cards[i].Name)}</h3>", card);
            Assert.Matches($@"<span class=""occasion__go"" aria-hidden=""true"">\s*<svg", card);   // the arrow is decoration: the link's name is its text
            Assert.Contains($"<span class=\"occasion__count\">{Cards[i].Count}</span>", card);
            Assert.DoesNotContain("<a ", card);   // a link inside a link is not allowed
        }
    }

    // The expected links are written out here on purpose. A test that read SiteLinks would agree with a typo in SiteLinks.
    // The six occasions, in page order: the header's "Dịp" menu and the footer's "Dịp" column list the same six pages.
    private static readonly (string Href, string Label)[] OccasionLinks =
    [
        ("/dip/tet", "Tết"), ("/dip/valentine", "Valentine"), ("/dip/phu-nu", "8/3 và 20/10"), ("/dip/trung-thu", "Trung thu"), ("/dip/20-11", "20/11"), ("/dip/giang-sinh", "Giáng sinh"),
    ];

    // "Dịp" goes to the six cards on the home page, and its menu comes right after it.
    private static readonly (string Href, string Label)[] HeaderLinks =
    [
        ("/", "Trang chủ"), ("/builder", "Tạo hộp quà"), ("/#cho-tung-dip", "Dịp"), .. OccasionLinks,
        ("/about", "Giới thiệu"), ("/blog", "Blog"), ("/track", "Tra cứu đơn hàng"),
    ];

    private static readonly (string Href, string Label)[] FooterLinks =
    [
        ("/builder", "Tạo hộp quà"), ("/about", "Giới thiệu"), ("/blog", "Blog"), ("/track", "Tra cứu đơn hàng"), .. OccasionLinks,
    ];

    // The links of one <nav>, in order, as (href, text). Looking inside one nav keeps a link in the footer from counting for the header.
    private static List<(string Href, string Label)> LinksIn(string html, string navClass)
    {
        var nav = Regex.Match(html, $@"<nav class=""{navClass}""[^>]*>([\s\S]*?)</nav>");
        Assert.True(nav.Success, $"no <nav class=\"{navClass}\"> on the page");
        return Regex.Matches(nav.Groups[1].Value, @"<a href=""([^""]*)""[^>]*>([^<]*)</a>")
            .Select(m => (m.Groups[1].Value, m.Groups[2].Value)).ToList();
    }

    // The footer has its links in two columns (two <nav> elements with the same class); this joins them in page order.
    private static List<(string Href, string Label)> LinksInAll(string html, string navClass)
    {
        var navs = Regex.Matches(html, $@"<nav class=""{navClass}""[^>]*>([\s\S]*?)</nav>");
        Assert.True(navs.Count > 0, $"no <nav class=\"{navClass}\"> on the page");
        return navs.SelectMany(nav => Regex.Matches(nav.Groups[1].Value, @"<a href=""([^""]*)""[^>]*>([^<]*)</a>")
            .Select(m => (m.Groups[1].Value, m.Groups[2].Value))).ToList();
    }

    // CSS hides one of the two logos, and a hidden image's alt text is not read: the name is on the link, so it has
    // one in both themes.
    [Fact]
    public async Task The_logo_link_has_its_name_in_both_themes()
    {
        var html = await GetHomeAsync();

        Assert.Contains("<a class=\"site-header__brand\" href=\"/\" aria-label=\"Peekbox, trang chủ\">", html);
        Assert.Matches(@"<img class=""logo logo--light"" src=""[^""]+"" alt="""" width=""110"" height=""34"">", html);
        Assert.Matches(@"<img class=""logo logo--dark"" src=""[^""]+"" alt="""" width=""110"" height=""34"">", html);
    }

    [Fact]
    public async Task The_header_has_its_links_and_the_occasion_menu_in_order_and_marks_the_current_page()
    {
        var html = await GetHomeAsync();

        Assert.Equal(HeaderLinks, LinksIn(html, "site-nav"));
        Assert.Single(Regex.Matches(html, "aria-current=\"page\""));
        Assert.Contains("<a href=\"/\" aria-current=\"page\">Trang chủ</a>", html);
    }

    [Fact]
    public async Task The_footer_has_its_links_and_the_six_occasions_in_order()
    {
        var html = await GetHomeAsync();

        Assert.Equal(FooterLinks, LinksInAll(html, "site-footer__links"));
    }

    // The terms and the privacy policy are one small line at the bottom, as in Bloomy's footer, not a column of their own.
    [Fact]
    public async Task The_footer_keeps_the_terms_and_privacy_in_one_line_at_the_bottom()
    {
        var html = await GetHomeAsync();

        Assert.Equal([("/legal#dieu-khoan", "Điều khoản"), ("/legal#bao-mat", "Chính sách bảo mật")], LinksIn(html, "site-footer__legal"));
        Assert.DoesNotContain("Pháp lý</h2>", html);
    }

    // "Dịp" has no page of its own: it jumps to the six cards on the home page, so that section needs its id.
    [Fact]
    public async Task The_home_page_has_the_section_the_Dip_link_jumps_to()
    {
        var html = await GetHomeAsync();

        Assert.Contains("<section class=\"home-section\" id=\"cho-tung-dip\"", html);
    }

    [Fact]
    public async Task The_cart_link_goes_to_the_cart()
    {
        var html = await GetHomeAsync();

        Assert.Contains("<a class=\"cart-link\" href=\"/cart\"", html);
    }
}
