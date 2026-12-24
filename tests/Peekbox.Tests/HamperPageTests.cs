using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

namespace Peekbox.Tests;

// The page of one ready hamper, /hop/{slug} (F15, decision 2026-11-20), and the cards that lead to it. Addresses and text are
// written out on purpose: a test that read SiteLinks or hampers.json would agree with a typo in them.
[Collection(DatabaseCollection.Name)]
public class HamperPageTests(PeekboxFixture fixture)
{
    private Visitor NewVisitor() => new(fixture.Client());

    private static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd");

    // The slip is the page's heart (round 2 mockup, option C): kicker, name, "n món, packaging", the lines, the packaging, the total.
    private static string SlipOf(string html) => html[html.IndexOf("<div class=\"slip\">", StringComparison.Ordinal)..html.IndexOf("<div class=\"hp-bar\"", StringComparison.Ordinal)];

    private static string StripOf(string html) => Regex.Match(html, @"<section class=""hp-strip""[\s\S]*?</section>").Value;

    [Fact]
    public async Task The_slip_has_the_kicker_the_name_the_count_every_line_the_packaging_the_total_and_both_notes()
    {
        var html = await NewVisitor().PageAsync("/hop/an-khang?from=tet");
        var slip = SlipOf(html);
        Assert.Contains("<p class=\"slip__kicker\">Tết · Biếu đồng nghiệp</p>", slip);
        Assert.Contains("<h1 class=\"slip__title\" tabindex=\"-1\">Hộp An Khang</h1>", slip);
        Assert.Contains("<p class=\"slip__for\">4 món, hộp giấy kraft</p>", slip);
        foreach (var name in new[] { "Cà phê phin giấy", "Kẹo dừa", "Mít sấy", "Bánh gừng" })
        {
            Assert.Matches($@"<span class=""slip__name"">{name}</span>\s*<span class=""slip__price num"">[\d.]+đ</span>", slip);
        }

        Assert.Matches(@"<span class=""slip__detail"">\d+ g, [^<]+</span>\s*<span class=""slip__detail"">(HSD \d{2}/\d{4}|Không có hạn dùng)</span>", slip);
        // The kraft box is free: the line is still there and says so (the occasion page's slip leaves a free packaging out).
        Assert.Matches(@"<span class=""slip__name"">Hộp giấy kraft</span>\s*<span class=""slip__price num"">Miễn phí</span>", slip);
        Assert.Matches(@"<p class=""slip__total""><span>Tổng tiền cả hộp</span><span class=""num"">300\.000đ</span></p>", slip);
        Assert.Contains("Đã gồm thuế. Phí giao hàng tính ở bước thanh toán.", slip);
        Assert.Contains("Sau khi chọn, bạn vẫn đổi được từng món. Hạn dùng được kiểm tra lại theo ngày giao bạn chọn.", slip);
        Assert.Contains("<title>Hộp An Khang · Peekbox</title>", html);
        // Shared on a chat app it has a name, a line and a photo with an absolute address.
        Assert.Matches(@"<meta property=""og:image"" content=""https?://[^""/]+/images/hampers/an-khang\.webp"">", html);
        Assert.Contains("<meta property=\"og:title\" content=\"Hộp An Khang · Peekbox\">", html);
    }

    [Fact]
    public async Task A_packaging_that_costs_shows_its_fee_in_the_slip()
    {
        var slip = SlipOf(await NewVisitor().PageAsync("/hop/hoang-kim?from=tet"));
        Assert.Matches(@"<span class=""slip__name"">Giỏ mây</span>\s*<span class=""slip__price num"">70\.000đ</span>", slip);
        Assert.Contains("<p class=\"slip__for\">9 món, giỏ mây</p>", slip);
    }

    [Fact]
    public async Task The_photo_and_the_strip_show_one_picture_per_line_each_a_link_to_the_item()
    {
        var html = await NewVisitor().PageAsync("/hop/an-khang?from=tet");
        Assert.Matches(@"<img class=""hp-photo"" src=""/images/hampers/an-khang\.webp"" alt=""Hộp An Khang: hộp quà mở nắp, bên trong có các món""", html);
        var strip = StripOf(html);
        Assert.Contains(">Trong hộp có 4 món</h2>", strip);
        Assert.Contains("data-row-fit", strip);
        Assert.Contains("aria-label=\"Các món trước\"", strip);
        Assert.Contains("aria-label=\"Các món tiếp theo\"", strip);
        Assert.Equal(4, Regex.Matches(strip, @"<li class=""hp-strip__item"">").Count);
        foreach (var (slug, name) in new[] { ("ca-phe-phin-giay", "Cà phê phin giấy"), ("keo-dua", "Kẹo dừa"), ("mit-say", "Mít sấy"), ("banh-gung", "Bánh gừng") })
        {
            Assert.Matches($@"<a class=""hp-strip__link"" href=""/items/{slug}""><span class=""hp-strip__frame""><img class=""hp-strip__photo"" src=""[^""]+"" alt="""" [^>]*></span><span class=""hp-strip__name"">{name}</span></a>", strip);
        }
    }

    // "n món" counts quantities (2 + 2 of two items in dai-cat: 9 pictures, 11 món).
    [Fact]
    public async Task A_hamper_with_two_of_an_item_counts_them_all_in_the_heading_and_the_slip_and_keeps_one_picture_per_line()
    {
        var html = await NewVisitor().PageAsync("/hop/dai-cat?from=tet");
        var strip = StripOf(html);
        Assert.Contains(">Trong hộp có 11 món</h2>", strip);
        Assert.Equal(9, Regex.Matches(strip, @"<li class=""hp-strip__item"">").Count);
        Assert.Contains("<p class=\"slip__for\">11 món, giỏ mây</p>", SlipOf(html));
        Assert.Equal(2, Regex.Matches(SlipOf(html), "Số lượng: 2").Count);
    }

    // More than four lines: four show, the rest wait behind "Xem thêm n món" (a plain <details>, so it works without a script).
    [Fact]
    public async Task A_slip_with_more_than_four_lines_shows_four_and_a_bar_that_opens_the_rest_and_the_total_and_button_stay_under()
    {
        var slip = SlipOf(await NewVisitor().PageAsync("/hop/hoang-kim?from=tet"));
        var open = slip.IndexOf("<details class=\"slip__more\">", StringComparison.Ordinal);
        Assert.True(open > 0);
        var before = slip[..open];
        var inside = slip[open..slip.IndexOf("</details>", open, StringComparison.Ordinal)];
        var after = slip[(slip.IndexOf("</details>", open, StringComparison.Ordinal) + 10)..];
        Assert.Equal(4, Regex.Matches(before, @"<li class=""slip__line"">").Count);
        Assert.Equal(5, Regex.Matches(inside, @"<li class=""slip__line"">").Count);
        Assert.Matches(@"<summary class=""slip__bar""><span class=""slip__bar-open"">Xem thêm 5 món</span><span class=""slip__bar-close"">Thu gọn</span>", inside);
        // The packaging, the total and the button are always in view under the bar.
        Assert.Matches(@"<span class=""slip__name"">Giỏ mây</span>", after);
        Assert.Contains("slip__total", after);
        Assert.Contains("Chọn hộp này", after);
    }

    [Fact]
    public async Task A_slip_with_four_lines_or_fewer_has_no_bar_and_the_occasion_pages_slip_never_has_one()
    {
        Assert.DoesNotContain("slip__more", await NewVisitor().PageAsync("/hop/an-khang?from=tet"));
        Assert.DoesNotContain("slip__more", await NewVisitor().PageAsync("/dip/tet?hop=hoang-kim"));
    }

    [Fact]
    public async Task The_other_hampers_are_the_same_budget_never_the_hamper_itself_and_the_heading_links_to_the_whole_occasion()
    {
        var html = await NewVisitor().PageAsync("/hop/an-khang?from=tet");
        var others = Regex.Match(html, @"<section class=""hp-others""[\s\S]*?</section>").Value;
        Assert.Contains(">Hộp Tết khác cùng mức 300.000đ</h2>", others);
        Assert.Contains("<a class=\"hp-others__all\" href=\"/dip/tet\">Xem tất cả 25 hộp Tết</a>", others);
        var links = Regex.Matches(others, @"<a class=""occ-card"" href=""(/hop/[^""]+)""").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(3, links.Count);
        Assert.DoesNotContain(links, l => l.StartsWith("/hop/an-khang"));
        Assert.All(links, l => Assert.EndsWith("?from=tet", l));
        // The three others of the 300.000đ budget (hampers.json), cheapest first as on the occasion page.
        Assert.Equal(["bep-tet", "ngot-ngao", "tra-chieu"], links.Select(l => l[5..l.IndexOf('?')]).Order().ToList());
        var totals = Regex.Matches(others, @"<b class=""occ-card__total num"">([\d.]+)đ</b>").Select(m => long.Parse(m.Groups[1].Value.Replace(".", ""))).ToList();
        Assert.Equal(totals.Order().ToList(), totals);
    }

    [Fact]
    public async Task A_budget_with_three_hampers_offers_the_other_two()
    {
        var html = await NewVisitor().PageAsync("/hop/hoa-giay?from=20-11");
        var others = Regex.Match(html, @"<section class=""hp-others""[\s\S]*?</section>").Value;
        Assert.Equal(2, Regex.Matches(others, @"<a class=""occ-card"" href=""/hop/").Count);
        Assert.Contains("Xem tất cả 15 hộp 20/11", others);
    }

    // "from" picks the colour, the kicker, the other hampers and the breadcrumb (H6).
    [Fact]
    public async Task The_kicker_the_colour_the_others_and_the_breadcrumb_follow_where_the_visitor_came_from()
    {
        var teachers = await NewVisitor().PageAsync("/hop/hoa-giay?from=20-11");
        Assert.Contains("<p class=\"slip__kicker\">20/11 · Tặng cô, tặng mẹ</p>", teachers);
        Assert.Contains("occ--teachers", teachers);
        Assert.Contains("Hộp 20/11 khác cùng mức 800.000đ", teachers);
        var women = await NewVisitor().PageAsync("/hop/hoa-giay?from=phu-nu");
        Assert.Contains("<p class=\"slip__kicker\">8/3 và 20/10 · Tặng cô, tặng mẹ</p>", women);
        Assert.Contains("occ--women", women);
        Assert.Contains("href=\"/hop/", Regex.Match(women, @"<section class=""hp-others""[\s\S]*?</section>").Value);
        Assert.All(Regex.Matches(Regex.Match(women, @"<section class=""hp-others""[\s\S]*?</section>").Value, @"href=""(/hop/[^""]+)""").Select(m => m.Groups[1].Value), l => Assert.EndsWith("?from=phu-nu", l));
    }

    [Fact]
    public async Task The_old_parts_are_gone()
    {
        var html = await NewVisitor().PageAsync("/hop/an-khang?from=tet");
        Assert.DoesNotContain("Bên trong hộp", html);
        Assert.DoesNotContain("Cùng dịp", html);
        Assert.DoesNotContain("hp-chip", html);
        Assert.DoesNotContain("hp-facts", html);
        Assert.DoesNotContain("hp-promises", html);
        Assert.DoesNotContain("Hạn sớm nhất", html);
    }

    [Fact]
    public async Task An_unknown_hamper_is_a_404_and_the_page_answers_HEAD()
    {
        var visitor = NewVisitor();
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync("/hop/khong-co")).StatusCode);
        var head = await fixture.Client().SendAsync(new HttpRequestMessage(HttpMethod.Head, "/hop/an-khang"), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, head.StatusCode);
    }

    // "from" picks the breadcrumb. An occasion the hamper is not in, or an address, is not believed: the first occasion is used.
    // "builder" is now one of those unknown words: the builder's "Hộp gợi ý" strip that sent it was removed (2026-12-20).
    [Theory]
    [InlineData("/hop/an-khang", "<a href=\"/dip/tet\">Tết</a>")]
    [InlineData("/hop/an-khang?from=tet", "<a href=\"/dip/tet\">Tết</a>")]
    [InlineData("/hop/an-khang?from=valentine", "<a href=\"/dip/tet\">Tết</a>")]
    [InlineData("/hop/an-khang?from=https://example.com", "<a href=\"/dip/tet\">Tết</a>")]
    [InlineData("/hop/an-khang?from=builder", "<a href=\"/dip/tet\">Tết</a>")]
    public async Task The_breadcrumb_follows_where_the_visitor_came_from(string path, string crumb)
    {
        var html = await NewVisitor().PageAsync(path);
        var crumbs = Regex.Match(html, @"<nav class=""breadcrumb""[\s\S]*?</nav>").Value;
        Assert.Contains(crumb, crumbs);
        Assert.Contains("<li><span aria-current=\"page\">Hộp An Khang</span></li>", crumbs);
    }

    [Fact]
    public async Task Without_a_box_the_button_on_the_page_is_a_form_that_says_it_comes_from_the_page()
    {
        var html = await NewVisitor().PageAsync("/hop/an-khang?from=tet");
        Assert.Matches(@"<form method=""post"" action=""/dip/dung-hop""> <input type=""hidden"" name=""slug"" value=""an-khang""> <input type=""hidden"" name=""from"" value=""tet""> <input type=""hidden"" name=""detail"" value=""true"">", html);
        Assert.DoesNotContain("Thay hộp hiện tại?", html);
        // The phone's bar is there but hidden until the script shows it.
        Assert.Contains("<div class=\"hp-bar\" data-bottom-bar data-buy-bar hidden>", html);
        Assert.Contains("data-buy-main", html);
    }

    // A refusal (the box holds items and the visitor did not say "Thay hộp", or an item is short) comes back to the page the
    // button was on, with the same "from"; the card's own way back is unchanged.
    [Fact]
    public async Task A_refusal_from_the_page_comes_back_to_the_page_and_never_to_an_address_from_the_request()
    {
        var visitor = NewVisitor();
        await visitor.PostAsync("/builder", new() { ["budget"] = "500000", ["deliveryDate"] = Iso(TestDates.Delivery) });
        await visitor.PostAsync("/builder/quantity", new() { ["slug"] = "tra-lai", ["quantity"] = "1" });

        var response = await visitor.PostAsync("/dip/dung-hop", new() { ["slug"] = "sum-vay", ["from"] = "tet", ["detail"] = "true" });
        Assert.Equal("/hop/sum-vay?from=tet", response.Headers.Location?.OriginalString);
        response = await visitor.PostAsync("/dip/dung-hop", new() { ["slug"] = "sum-vay", ["from"] = "builder", ["detail"] = "true" });
        Assert.Equal("/hop/sum-vay", response.Headers.Location?.OriginalString);   // no longer a place of its own
        response = await visitor.PostAsync("/dip/dung-hop", new() { ["slug"] = "sum-vay", ["from"] = "https://example.com", ["detail"] = "true" });
        Assert.Equal("/hop/sum-vay", response.Headers.Location?.OriginalString);
        response = await visitor.PostAsync("/dip/dung-hop", new() { ["slug"] = "sum-vay", ["from"] = "tet" });
        Assert.Equal("/dip/tet?hop=sum-vay#occ-slip", response.Headers.Location?.OriginalString);

        // With items in the box the page asks first, and the question's form carries the same marker.
        var html = await visitor.PageAsync("/hop/sum-vay?from=tet");
        Assert.Contains("Thay hộp hiện tại?", html);
        Assert.Matches(@"name=""replace"" value=""true""", html);
        Assert.Matches(@"<input type=""hidden"" name=""detail"" value=""true"">\s*<input type=""hidden"" name=""replace"" value=""true"">", html.Replace("\n", " ").Replace("  ", " ").Replace("> <", ">\n<"));
    }

    [Fact]
    public async Task A_hamper_with_an_item_short_says_which_one_has_its_button_off_and_no_bar()
    {
        await fixture.WithDbAsync(db => db.Products.Where(p => p.Slug == "yen-sao-50g").ExecuteUpdateAsync(s => s.SetProperty(p => p.Stock, 0)));
        try
        {
            var html = await NewVisitor().PageAsync("/hop/yen-xuan?from=tet");
            Assert.Contains("Yến sào tinh chế 50 g đang hết hàng.", html);
            Assert.DoesNotContain("badge--danger", html);
            Assert.Matches(@"<button type=""button"" class=""btn hamper__use"" disabled aria-describedby=""hop-yen-xuan-trang-ly-do"">Tạm chưa chọn được</button>", html);
            Assert.DoesNotContain("data-buy-bar", html);
        }
        finally
        {
            await fixture.WithDbAsync(db => db.Products.Where(p => p.Slug == "yen-sao-50g").ExecuteUpdateAsync(s => s.SetProperty(p => p.Stock, 15)));
        }
    }

    // Each card on an occasion page is one link, and a click on it opens that hamper's slip on the same page (the round 2 mockup).
    // The slip's "Chọn hộp này" is the way into the box; the hamper's own page is reached from the home page and the related list.
    [Fact]
    public async Task Each_card_on_an_occasion_page_is_one_link_to_its_slip_with_no_popover_and_no_button()
    {
        var html = await NewVisitor().PageAsync("/dip/tet");
        Assert.Contains("<h3 class=\"occ-card__name\">Hộp An Khang</h3>", html);
        Assert.Single(Regex.Matches(html, @"<a class=""occ-card"" href=""/dip/tet\?hop=an-khang#occ-slip"""));
        Assert.DoesNotContain("Xem từng món", html);
        Assert.DoesNotContain("hamper-items", html);
        Assert.DoesNotContain("card-go", html);
    }

    // Step 2 has no "Hộp gợi ý" strip any more (2026-12-20 redesign): the ready hampers are one link away, to the same occasion
    // page as step 1's "Hoặc chọn một hộp có sẵn" (both from BuilderController.SeasonOccasion).
    [Fact]
    public async Task Step_2_links_to_the_ready_hampers_of_the_season_instead_of_a_strip()
    {
        var visitor = NewVisitor();
        var stepOne = await visitor.PageAsync("/builder");
        var season = Regex.Match(stepOne, @"<a class=""start__link"" href=""(/dip/[a-z0-9-]+)"">").Groups[1].Value;
        Assert.NotEqual("", season);

        await visitor.PostAsync("/builder", new() { ["budget"] = "500000", ["deliveryDate"] = Iso(TestDates.Delivery) });
        var html = await visitor.PageAsync("/builder/chon-mon");
        Assert.Contains($"<a class=\"pick__link\" href=\"{season}\">Xem hộp quà có sẵn</a>", html);
        Assert.DoesNotContain("Hộp gợi ý", html);
        Assert.DoesNotContain("from=builder", html);
        Assert.DoesNotContain("Chọn hộp này", html);
    }
}
