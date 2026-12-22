using System.Net;
using System.Text.RegularExpressions;

namespace Peekbox.Tests;

// The About page and the terms and privacy page (F54, F55).
[Collection(DatabaseCollection.Name)]
public class AboutLegalPageTests(PeekboxFixture fixture)
{
    private async Task<(HttpStatusCode Status, string Html)> GetAsync(string path)
    {
        var response = await fixture.Client().GetAsync(path);
        // Razor encodes Vietnamese letters as entities; decode them to compare text. Whitespace is collapsed as a browser shows it.
        return (response.StatusCode, Regex.Replace(WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()), @"\s+", " "));
    }

    [Fact]
    public async Task The_about_page_shows_the_story_the_steps_the_commitments_and_the_questions()
    {
        var (status, html) = await GetAsync("/about");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("<title>Giới thiệu Peekbox · Peekbox</title>", html);
        Assert.Contains("<h1 class=\"about-intro__title\" id=\"about-title\">Giới thiệu Peekbox</h1>", html);
        Assert.Contains("<h2 class=\"about__heading\" id=\"about-section-1\">Peekbox hoạt động thế nào</h2>", html);
        Assert.Contains("<h2 class=\"about__heading\" id=\"cam-ket\">Cam kết của chúng tôi</h2>", html);
        Assert.Equal(4, html.Split("class=\"about-steps__number\"").Length - 1);
        Assert.Equal(3, html.Split("class=\"about-promise\"").Length - 1);
        Assert.Contains("<h3 class=\"about-promise__title\">Tổng tiền rõ ràng</h3>", html);
        Assert.Equal(6, html.Split("<details class=\"about-faq__item\">").Length - 1);
        Assert.Single(Regex.Matches(html, "id=\"cam-ket\""));
        // The contact details are the shop's, from one place (ShopInfo).
        var contact = Regex.Match(html, @"<ul class=""about-contact"">[\s\S]*?</ul>").Value;
        Assert.Contains("href=\"tel:0900000001\">0900 000 001</a>", contact);
        Assert.Contains("href=\"mailto:hello@peekbox.example\">hello@peekbox.example</a>", contact);
        Assert.Contains(">zalo.me/0900000001</a>", contact);
        Assert.Contains("Hỗ trợ mỗi ngày, 7:00 – 21:30.", html);
        Assert.Contains("Hạn sử dụng an toàn hoạt động thế nào", html);
        Assert.Contains("Giao hàng và thanh toán", html);
        Assert.Contains("href=\"/builder\">Tạo hộp quà</a>", html);
        // Static files carry a fingerprint in their name (team-packing.54vesfuy65.webp).
        Assert.Matches(@"src=""/images/about/team-packing(\.\w+)?\.webp""", html);
    }

    // The menu and the footer have no "Cam kết" link: the commitments are a part of this page. "Giới thiệu" is the one marked.
    [Fact]
    public async Task There_is_no_Cam_ket_link_in_the_menu_or_the_footer_and_Gioi_thieu_is_marked_on_the_about_page()
    {
        var (_, html) = await GetAsync("/about");
        var menu = Regex.Matches(html, @"<nav class=""site-nav""[\s\S]*?</nav>").Single().Value;
        var footer = Regex.Matches(html, @"<footer class=""site-footer""[\s\S]*?</footer>").Single().Value;

        Assert.Contains("<a href=\"/about\" aria-current=\"page\">Giới thiệu</a>", menu);
        Assert.DoesNotContain("Cam kết", menu);
        Assert.DoesNotContain("Cam kết", footer);
        Assert.Equal(1, menu.Split("aria-current").Length - 1);
    }

    [Fact]
    public async Task The_legal_page_has_a_visible_title_both_texts_and_a_contents_list_for_every_section()
    {
        var (status, html) = await GetAsync("/legal");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("<h1 class=\"legal__title\">Điều khoản và bảo mật</h1>", html);
        // Both the list beside the text and the "Mục lục" that opens on a phone: every link has its target.
        var links = Regex.Matches(html, @"href=""#((?:dieu-khoan|bao-mat)-\d+)""").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(40, links.Count);
        Assert.All(links.Distinct(), id => Assert.Single(Regex.Matches(html, $"id=\"{id}\"")));
        Assert.Contains("<summary>Mục lục</summary>", html);
        Assert.Contains("<li><a href=\"#dieu-khoan-1\">Phạm vi áp dụng</a></li>", html);
        Assert.Contains("<h2 class=\"legal-text__title\" id=\"dieu-khoan\">Điều khoản sử dụng</h2>", html);
        Assert.Single(Regex.Matches(html, "<h1[ >]"));   // one h1 for the page, the two texts are its h2
        Assert.Contains("<h2 class=\"legal-text__title\" id=\"bao-mat\">Chính sách bảo mật</h2>", html);
        Assert.Equal(20, html.Split("class=\"legal-text__heading\"").Length - 1);
        Assert.Contains("1. Phạm vi áp dụng", html);
        Assert.Contains("6. Cookie và bộ nhớ trình duyệt", html);
    }

    // The links in the footer and the menu (SiteLinks) point at ids this page really has.
    [Theory]
    [InlineData("/legal", "dieu-khoan")]
    [InlineData("/legal", "bao-mat")]
    public async Task Every_link_to_a_place_on_these_pages_has_its_target(string path, string id)
    {
        var (_, html) = await GetAsync(path);

        Assert.Contains($"id=\"{id}\"", html);
        Assert.Contains($"href=\"{path}#{id}\"", (await GetAsync("/")).Html);
    }
}
