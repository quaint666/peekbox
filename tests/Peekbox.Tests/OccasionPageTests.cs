using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Peekbox.Web.Data;
using Peekbox.Web.Services;

namespace Peekbox.Tests;

// The occasion pages and "Chọn hộp này" (F15, decision 2026-11-17). Addresses and text are written out on purpose: a
// test that read SiteLinks or hampers.json would agree with a typo in them.
[Collection(DatabaseCollection.Name)]
public class OccasionPageTests(PeekboxFixture fixture)
{
    private Visitor NewVisitor() => new(fixture.Client());

    private static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd");

    // A visitor whose box holds one item, with a budget and the test delivery date saved.
    private async Task<Visitor> VisitorWithBoxAsync(string budget)
    {
        var visitor = NewVisitor();
        Assert.Equal(HttpStatusCode.Redirect, (await visitor.PostAsync("/builder", new() { ["budget"] = budget, ["deliveryDate"] = Iso(TestDates.Delivery) })).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await visitor.PostAsync("/builder/quantity", new() { ["slug"] = "tra-lai", ["quantity"] = "1" })).StatusCode);
        return visitor;
    }

    private static string Token(HttpResponseMessage response) =>
        Regex.Match(string.Join(";", response.Headers.GetValues("Set-Cookie")), Regex.Escape(HamperCookie.Name) + "=([^;]+)").Groups[1].Value;

    private Task<Hamper> HamperAsync(string token) => fixture.WithDbAsync(db => db.Hampers.AsNoTracking()
        .Include(h => h.Items).ThenInclude(l => l.Product).SingleAsync(h => h.Token == token));

    // The next date under the title (decision 2026-12-21). The real clock moves, so these check the shape, not a day count.
    [Fact]
    public async Task The_tet_page_shows_the_next_tet_with_its_weekday_and_the_days_left()
    {
        var html = await NewVisitor().PageAsync("/dip/tet");
        Assert.Matches(@"occasion__day"">\s*<strong>Tết [^<:]+: (thứ [^<]+|Chủ Nhật) \d{2}/\d{2}/\d{4}</strong>", html);
        Assert.Matches(@"occasion__left"">(Còn \d+ ngày|Hôm nay)</span>", html);
    }

    // An occasion with no hampers has nothing to show, so it is not a page: the same 404 as an address that is no occasion.
    // (It was a 500: the page picked the first of an empty list.) The row is added and removed inside the test.
    [Fact]
    public async Task An_occasion_with_no_hampers_is_not_found_not_an_error()
    {
        await fixture.WithDbAsync(async db =>
        {
            db.Occasions.Add(new Occasion { Id = "empty-test", Name = "Empty", Title = "Empty", Chip = "Empty", Lead = "Empty", Accent = "tet", ImagePath = "/img/none.jpg", SortOrder = 99 });
            await db.SaveChangesAsync();
            return 0;
        });
        try
        {
            Assert.Equal(HttpStatusCode.NotFound, (await fixture.Client().GetAsync("/dip/empty-test", TestContext.Current.CancellationToken)).StatusCode);
        }
        finally
        {
            await fixture.WithDbAsync(db => db.Occasions.Where(o => o.Id == "empty-test").ExecuteDeleteAsync());
        }
    }

    [Theory]
    [InlineData("/dip/phu-nu", 2)]
    [InlineData("/dip/giang-sinh", 1)]
    [InlineData("/dip/valentine", 1)]
    [InlineData("/dip/trung-thu", 1)]
    [InlineData("/dip/20-11", 1)]
    public async Task Each_occasion_page_has_one_date_line_per_day_it_celebrates(string path, int lines)
    {
        var html = await NewVisitor().PageAsync(path);
        Assert.Equal(lines, Regex.Matches(html, "class=\"occasion__day\"").Count);
    }

    // The page as the visitor reads it: the cards of the grid, and the slip beside them (the plan's two parts of #occ-pick).
    private static string GridOf(string html) => html[html.IndexOf("class=\"occ-grid\"", StringComparison.Ordinal)..html.IndexOf("id=\"occ-slip\"", StringComparison.Ordinal)];

    private static string SlipOf(string html) => html[html.IndexOf("id=\"occ-slip\"", StringComparison.Ordinal)..html.IndexOf("class=\"occ-bloomy\"", StringComparison.Ordinal)];

    private static List<string> CardNames(string html) =>
        Regex.Matches(GridOf(html), @"<h3 class=""occ-card__name"">([^<]+)</h3>").Select(m => m.Groups[1].Value).ToList();

    private static List<long> CardTotals(string html) =>
        Regex.Matches(GridOf(html), @"<b class=""occ-card__total num"">([\d.]+)đ</b>").Select(m => long.Parse(m.Groups[1].Value.Replace(".", ""))).ToList();

    private static string SlipName(string html) => Regex.Match(SlipOf(html), @"<h2 class=""slip__title"">([^<]+)</h2>").Groups[1].Value;

    private static List<string> BudgetLinks(string html) =>
        Regex.Matches(html, @"<a class=""occ-budget__link""[^>]*>([^<]+)</a>").Select(m => m.Groups[1].Value).ToList();

    [Theory]
    [InlineData("/dip/tet", "Hộp quà Tết", new[] { "Tất cả", "300.000đ", "500.000đ", "800.000đ", "1 triệu", "2 triệu", "5 triệu", "10 triệu" })]
    [InlineData("/dip/20-11", "Hộp quà 20/11", new[] { "Tất cả", "300.000đ", "500.000đ", "800.000đ", "1 triệu", "2 triệu" })]
    [InlineData("/dip/phu-nu", "Hộp quà 8/3 và 20/10", new[] { "Tất cả", "300.000đ", "500.000đ", "800.000đ", "1 triệu", "2 triệu" })]
    public async Task Each_occasion_page_shows_its_title_and_its_budget_links_in_order(string path, string title, string[] links)
    {
        var html = await NewVisitor().PageAsync(path);
        Assert.Contains($"<h1 class=\"occ-hero__title\">{title}</h1>", html);
        Assert.Equal(links, BudgetLinks(html));
        // "Tất cả" is the chosen one, and the group is named by its heading.
        Assert.Matches(@"<h2 class=""occ-budget__title"" id=""occ-budget-title"">Ngân sách</h2>\s*<div class=""occ-budget__row"" role=""group"" aria-labelledby=""occ-budget-title"" data-edges>\s*<a class=""occ-budget__link"" href=""/dip/[^""?]+"" aria-current=""true"">Tất cả</a>", html);
        Assert.Single(Regex.Matches(html, @"class=""occ-budget__link""[^>]*aria-current=""true"""));
    }

    [Fact]
    public async Task All_budgets_show_every_hamper_cheapest_first_and_the_slip_is_the_cheapest()
    {
        var html = await NewVisitor().PageAsync("/dip/tet");
        var totals = CardTotals(html);
        Assert.Equal(25, totals.Count);
        Assert.Equal(totals.Order(), totals);
        Assert.Equal(CardNames(html)[0], SlipName(html));
        // The cheapest card is the chosen one.
        Assert.Single(Regex.Matches(GridOf(html), @"aria-current=""true"""));
        Assert.Matches(@"<li><a class=""occ-card"" href=""[^""]+"" aria-current=""true""><span class=""occ-card__frame""><img[^>]*alt=""""", GridOf(html));
    }

    [Fact]
    public async Task A_budget_link_shows_only_the_hampers_of_that_budget_and_marks_itself()
    {
        var html = await NewVisitor().PageAsync("/dip/tet?ngan-sach=500000");
        Assert.Equal(4, CardNames(html).Count);
        Assert.All(CardTotals(html), total => Assert.InRange(total, 1, 500_000));
        Assert.Contains("<a class=\"occ-budget__link\" href=\"/dip/tet?ngan-sach=500000\" aria-current=\"true\">500.000đ</a>", html);
        Assert.DoesNotContain("href=\"/dip/tet\" aria-current=\"true\"", html);
        Assert.Contains("href=\"/dip/tet\">Tất cả</a>", html);
        // A card keeps the budget when it is chosen.
        Assert.Matches(@"href=""/dip/tet\?ngan-sach=500000&hop=[a-z-]+#occ-slip""", GridOf(html));
        Assert.Equal(CardNames(html)[0], SlipName(html));
    }

    [Theory]
    [InlineData("123")]
    [InlineData("300000000")]
    [InlineData("-5")]
    [InlineData("0")]
    public async Task A_number_that_is_not_one_of_the_budgets_shows_all_and_is_never_echoed(string value)
    {
        var html = await NewVisitor().PageAsync("/dip/tet?ngan-sach=" + value);
        Assert.Equal(25, CardNames(html).Count);
        Assert.DoesNotContain("ngan-sach=" + value, html);
        Assert.Contains("href=\"/dip/tet\" aria-current=\"true\">Tất cả</a>", html);
    }

    [Fact]
    public async Task A_budget_that_is_not_a_number_is_a_400()
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await NewVisitor().GetAsync("/dip/tet?ngan-sach=abc")).StatusCode);
    }

    [Fact]
    public async Task A_shown_hamper_in_the_address_is_the_slip_and_the_chosen_card()
    {
        var html = await NewVisitor().PageAsync("/dip/tet?hop=sum-vay");
        Assert.Equal("Hộp Sum Vầy", SlipName(html));
        Assert.Matches(@"<a class=""occ-card"" href=""/dip/tet\?hop=sum-vay#occ-slip"" aria-current=""true"">", GridOf(html));
        Assert.Matches(@"<h3 class=""occ-card__name"">Hộp Sum Vầy</h3>", GridOf(html));
    }

    [Theory]
    [InlineData("/dip/tet?hop=hoa-giay")]                       // a hamper of other occasions
    [InlineData("/dip/tet?hop=khong-co")]
    [InlineData("/dip/tet?ngan-sach=300000&hop=sum-vay")]       // a hamper of another budget
    [InlineData("/dip/tet?hop=%3Cscript%3Ealert(1)%3C%2Fscript%3E")]
    public async Task A_hamper_that_is_not_shown_gives_the_cheapest_shown_and_is_never_echoed(string path)
    {
        var html = await NewVisitor().PageAsync(path);
        Assert.Equal(CardNames(html)[0], SlipName(html));
        Assert.DoesNotContain("<script>alert", html);
        Assert.DoesNotContain("hop=khong-co", html);
        Assert.DoesNotContain("%3Cscript", html);
    }

    [Theory]
    [InlineData("/dip/tet", "Hộp biếu gia đình, đồng nghiệp và đối tác. 25 hộp có sẵn, giá gồm cả hộp và thuế. Bạn giữ nguyên hoặc đổi món tùy ý.")]
    [InlineData("/dip/giang-sinh", "15 hộp có sẵn, giá gồm cả hộp và thuế. Bạn giữ nguyên hoặc đổi món tùy ý.")]
    [InlineData("/dip/20-11", "Hộp gọn để tri ân thầy cô, dễ chia theo quỹ lớp. 15 hộp có sẵn, giá gồm cả hộp và thuế. Bạn giữ nguyên hoặc đổi món tùy ý.")]
    public async Task The_lead_is_the_short_text_of_the_occasion_and_the_count_of_all_its_hampers(string path, string lead)
    {
        var html = await NewVisitor().PageAsync(path);
        Assert.Contains($"<p class=\"occ-hero__lead\">{lead}</p>", html);
    }

    [Fact]
    public async Task The_lead_count_does_not_change_with_the_budget_chosen()
    {
        Assert.Contains("25 hộp có sẵn", await NewVisitor().PageAsync("/dip/tet?ngan-sach=500000"));
    }

    [Fact]
    public async Task The_start_button_is_in_the_hero_and_goes_to_the_builder_in_the_occasions_colour()
    {
        var html = await NewVisitor().PageAsync("/dip/tet");
        Assert.Matches(@"<a class=""btn btn--lg occ-hero__start"" href=""/builder"">Tự tạo hộp từ đầu\s*<svg", html);
        var css = await File.ReadAllTextAsync(Path.Combine(RepoRoot.WebProject, "wwwroot", "css", "occasion.css"), TestContext.Current.CancellationToken);
        Assert.Matches(@"\.occ-hero__start\s*\{[^}]*background:\s*var\(--occ-solid\)", css);
    }

    // The budget bar stays under the sticky header. jsdom and the test host cannot see layout, so this only reads the rule that
    // does it; how it looks was checked in three browsers.
    [Fact]
    public void The_budget_bar_is_sticky_under_the_header()
    {
        var css = File.ReadAllText(Path.Combine(RepoRoot.WebProject, "wwwroot", "css", "occasion.css"));
        Assert.Matches(@"\.occ-budget\s*\{[^}]*position:\s*sticky;[^}]*top:\s*var\(--site-header-height\);", css);
        Assert.Matches(@"\.occ-slipbox\s*\{[^}]*position:\s*sticky;", css);
    }

    [Fact]
    public async Task The_page_has_the_dialog_for_the_phone_and_its_close_text_comes_from_the_page()
    {
        var html = await NewVisitor().PageAsync("/dip/tet");
        Assert.Matches(@"<dialog class=""occ-dialog"" id=""occ-dialog"" aria-label=""Chi tiết hộp quà""[^>]*>\s*<button type=""button"" class=""btn btn--outline occ-dialog__close"" data-close>Đóng</button>\s*</dialog>", html);
    }

    // The slip beside the grid: what is in the hamper, from the data, the way the mockup draws it.
    [Fact]
    public async Task The_slip_lists_the_items_with_their_weight_origin_expiry_and_the_packaging_and_the_total()
    {
        var html = await NewVisitor().PageAsync("/dip/tet?hop=sum-vay");
        var slip = SlipOf(html);
        Assert.Contains("<p class=\"slip__for\">Biếu gia đình, hộp cứng có nơ</p>", slip);
        Assert.Matches(@"<span class=""slip__name"">Trà sen[^<]*</span>\s*<span class=""slip__price num"">[\d.]+đ</span>", slip);
        Assert.Matches(@"<span class=""slip__detail"">\d+ g, [^<]+</span>\s*<span class=""slip__detail"">(HSD \d{2}/\d{4}|Không có hạn dùng)</span>", slip);
        Assert.Matches(@"<span class=""slip__name"">Hộp cứng có nơ</span>\s*<span class=""slip__price num"">40\.000đ</span>", slip);
        // Trà sen 180.000 + Hạt điều 150.000 + Mứt gừng 90.000 + Hộp cứng có nơ 40.000.
        Assert.Matches(@"<p class=""slip__total""><span>Tổng tiền cả hộp</span><span class=""num"">460\.000đ</span></p>", slip);
        Assert.Contains("Chọn hộp này", slip);
    }

    [Fact]
    public async Task A_line_with_more_than_one_says_how_many_and_a_line_of_one_does_not()
    {
        var truongTho = SlipOf(await NewVisitor().PageAsync("/dip/tet?hop=truong-tho"));
        Assert.Contains("Số lượng: 2", truongTho);
        Assert.DoesNotContain("Số lượng: 1", truongTho);
        Assert.DoesNotContain("Số lượng", SlipOf(await NewVisitor().PageAsync("/dip/tet?hop=sum-vay")));
    }

    [Fact]
    public async Task A_card_is_one_link_with_a_photo_the_name_and_total_and_who_it_is_for_and_nothing_else()
    {
        var card = Regex.Match(GridOf(await NewVisitor().PageAsync("/dip/tet?ngan-sach=500000&hop=sum-vay")), @"<li><a class=""occ-card"" href=""/dip/tet\?ngan-sach=500000&hop=sum-vay#occ-slip""[\s\S]*?</a></li>").Value;
        Assert.Matches(@"<span class=""occ-card__frame""><img class=""occ-card__photo"" src=""[^""]+"" alt="""" width=""570"" height=""380"" loading=""lazy"">", card);
        Assert.Contains("<h3 class=\"occ-card__name\">Hộp Sum Vầy</h3>", card);
        Assert.Contains("<b class=\"occ-card__total num\">460.000đ</b>", card);
        Assert.Contains("<span class=\"occ-card__who\">Biếu gia đình</span>", card);
        Assert.DoesNotContain("<button", card);
        Assert.DoesNotContain("Hạn sớm nhất", card);
    }

    [Fact]
    public async Task Every_occasion_page_answers_with_its_own_colour_class()
    {
        var accents = new Dictionary<string, string> { ["tet"] = "tet", ["valentine"] = "valentine", ["phu-nu"] = "women", ["trung-thu"] = "midautumn", ["20-11"] = "teachers", ["giang-sinh"] = "christmas" };
        foreach (var (id, accent) in accents)
        {
            Assert.Contains($"<div class=\"occ occ--{accent}\">", await NewVisitor().PageAsync("/dip/" + id));
        }
    }

    // Every accent has its own rule giving the ink, the soft colour and the solid colour the budget bar and the buttons use; an
    // accent with no rule shows white buttons on a white page (found on the Christmas page).
    [Theory]
    [InlineData("tet")]
    [InlineData("teachers")]
    [InlineData("women")]
    [InlineData("valentine")]
    [InlineData("midautumn")]
    [InlineData("christmas")]
    public async Task Every_accent_has_a_rule_with_its_ink_soft_and_solid_colours(string accent)
    {
        var css = await File.ReadAllTextAsync(Path.Combine(RepoRoot.WebProject, "wwwroot", "css", "occasion.css"), TestContext.Current.CancellationToken);
        Assert.Matches($@"(?m)^\.occ--{accent} \{{ --occ-ink: var\(--occasion-ink-{accent}\);[^}}\n]*--occ-soft: var\(--occasion-soft-{accent}\);[^}}\n]*--occ-solid: var\(--accent-{accent}\); \}}$", css);
    }

    // Without the script a phone still reaches the slip: it sits under the whole grid (a card's link jumps to it, #occ-slip), and
    // is hidden on a phone only once occasion.ts has marked the page (it then opens the slip in the dialog). Under one card it
    // would push the cards after it down.
    [Fact]
    public async Task A_phone_without_the_script_shows_the_slip_under_the_grid_and_with_it_hides_it()
    {
        var css = await File.ReadAllTextAsync(Path.Combine(RepoRoot.WebProject, "wwwroot", "css", "occasion.css"), TestContext.Current.CancellationToken);
        Assert.Matches(@"\.occ\[data-script\] \.occ-pick > \.occ-slipbox\s*\{\s*display:\s*none;", css);
        Assert.DoesNotMatch(@"(?m)^\s*\.occ-pick > \.occ-slipbox\s*\{\s*display:\s*none", css);
        Assert.Contains("id=\"occ-slip\"", await NewVisitor().PageAsync("/dip/tet"));
    }

    // The slim bar: where you are. The other occasions are in the header's "Dịp" menu, so the page has no "Dịp khác" menu of its
    // own (owner, 2026-11-21); the breadcrumb stays (owner's rule, decisions.md 2026-11-21).
    [Fact]
    public async Task The_slim_bar_has_only_the_crumb()
    {
        var html = await NewVisitor().PageAsync("/dip/trung-thu");

        var bar = Regex.Match(html, @"<div class=""crumb-bar"">[\s\S]*?</nav>").Value;
        Assert.Contains("<a href=\"/\">Trang chủ</a>", bar);
        Assert.Contains("<span aria-current=\"page\">Trung thu</span>", bar);
        Assert.DoesNotContain("Dịp khác", html);
        Assert.DoesNotContain("occ-switch", html);
        Assert.DoesNotContain("style=", html);
    }

    // No repeated id, no reference to a missing id, every picture and form address real (the builder's checker).
    [Fact]
    public async Task Every_occasion_page_is_well_formed_with_and_without_a_box()
    {
        var withBox = await VisitorWithBoxAsync("300000");
        foreach (var path in new[] { "/dip/tet", "/dip/20-11", "/dip/phu-nu" })
        {
            BuilderItemsTests.AssertWellFormed(path, await NewVisitor().PageAsync(path));
            BuilderItemsTests.AssertWellFormed(path + " with a box", await withBox.PageAsync(path));
        }
    }

    [Fact]
    public async Task An_unknown_occasion_is_a_404()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await NewVisitor().GetAsync("/dip/khong-co")).StatusCode);
    }

    [Fact]
    public async Task Every_occasion_page_links_to_Bloomy_with_its_own_label()
    {
        const string bloomy = "href=\"https://bloomy.quaintshomelabdomain.uk\"";
        var labels = new Dictionary<string, string>
        {
            ["tet"] = "Xem hoa Tết trên Bloomy",
            ["valentine"] = "Xem hoa Valentine trên Bloomy",
            ["phu-nu"] = "Xem hoa 8/3 và 20/10 trên Bloomy",
            ["trung-thu"] = "Xem hoa Trung thu trên Bloomy",
            ["20-11"] = "Xem hoa 20/11 trên Bloomy",
            ["giang-sinh"] = "Xem hoa Giáng sinh trên Bloomy",
        };
        foreach (var (occasion, label) in labels)
        {
            var page = await NewVisitor().PageAsync("/dip/" + occasion);
            Assert.Contains("Tặng kèm hoa?", page);
            Assert.Contains("Bloomy là tiệm hoa cùng nhóm với Peekbox.", page);
            Assert.Contains(bloomy, page);
            Assert.Contains(label, page);
        }
    }

    [Fact]
    public async Task Without_a_box_the_button_is_a_form_and_the_page_asks_nothing()
    {
        var html = await NewVisitor().PageAsync("/dip/tet");
        Assert.DoesNotContain("Thay hộp hiện tại?", html);
        var form = Regex.Match(SlipOf(html), @"<form method=""post"" action=""/dip/dung-hop"">[\s\S]*?</form>").Value;
        Assert.Contains($"<input type=\"hidden\" name=\"slug\" value=\"{Regex.Match(GridOf(html), @"href=""/dip/tet\?hop=([a-z-]+)#occ-slip""").Groups[1].Value}\">", form);
        Assert.Contains("Chọn hộp này</button>", form);
        // The token is in the card's own form: without it a browser gets a blank 400 page (every POST needs it).
        Assert.Contains("name=\"__RequestVerificationToken\"", form);
    }

    [Fact]
    public async Task The_button_works_with_the_token_from_its_own_page_and_the_builder_says_what_was_added_once()
    {
        var visitor = NewVisitor();
        Assert.Equal(HttpStatusCode.Redirect, (await visitor.PostAsync("/builder", new() { ["budget"] = "500000", ["deliveryDate"] = Iso(TestDates.Delivery) })).StatusCode);
        // The token comes from the occasion page, as in a browser.
        await visitor.PageAsync("/dip/tet");
        var response = await visitor.PostAsync("/dip/dung-hop", new() { ["slug"] = "sum-vay", ["from"] = "tet" });
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/builder/chon-mon#chon-mon", response.Headers.Location?.OriginalString);

        var count = (await HamperAsync(Token(response))).Items.Sum(l => l.Quantity);
        var first = await visitor.PageAsync("/builder/chon-mon");
        Assert.Contains($"Đã thêm {count} món từ hộp “Hộp Sum Vầy”.", first);
        Assert.Contains("Bạn có thể sửa tiếp bên dưới.", first);
        Assert.DoesNotContain("deliveryDate\" autofocus", first);
        // Shown once: a second visit to the builder does not repeat it.
        Assert.DoesNotContain("Đã thêm", await visitor.PageAsync("/builder/chon-mon"));
    }

    [Fact]
    public async Task With_no_delivery_date_saved_step_1_says_what_was_added_shows_the_budget_taken_and_asks_for_the_date()
    {
        var visitor = NewVisitor();
        var response = await visitor.PostAsync("/dip/dung-hop", new() { ["slug"] = "sum-vay", ["from"] = "tet" });
        Assert.Equal("/builder", response.Headers.Location?.OriginalString);

        var count = (await HamperAsync(Token(response))).Items.Sum(l => l.Quantity);
        var html = await visitor.PageAsync("/builder");
        // Step 1 (builder.json used_note, decision 2026-12-19): what was added, and that the date is what is missing.
        Assert.Contains($"<p class=\"ok-note\" role=\"status\">Đã thêm {count} món từ Hộp Sum Vầy. Chọn ngày giao để tiếp tục.</p>", html);
        Assert.Contains("id=\"budget\" name=\"budget\" inputmode=\"numeric\" autocomplete=\"off\" aria-describedby=\"budget-error\" value=\"500.000đ\"", html);   // the budget came from the hamper
        // The date is what is missing, so its box has the cursor (decision 2026-12-19, as main's builder did).
        Assert.Contains("aria-describedby=\"date-error\" value=\"\" autofocus=\"autofocus\"", html);
    }

    [Fact]
    public async Task A_hamper_that_was_not_used_leaves_no_notice_on_the_builder()
    {
        var visitor = await VisitorWithBoxAsync("300000");
        Assert.DoesNotContain("Đã thêm", await visitor.PageAsync("/builder/chon-mon"));
        // Left alone (the question is still to be answered), so nothing was added either.
        await visitor.PostAsync("/dip/dung-hop", new() { ["slug"] = "sum-vay", ["from"] = "tet" });
        Assert.DoesNotContain("Đã thêm", await visitor.PageAsync("/builder/chon-mon"));
    }

    [Fact]
    public async Task Using_a_hamper_with_no_box_makes_one_with_its_items_packaging_and_budget()
    {
        var visitor = NewVisitor();
        var response = await visitor.PostAsync("/dip/dung-hop", new() { ["slug"] = "sum-vay", ["from"] = "tet" });
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        // No delivery date yet: step 1 of the builder, to pick one.
        Assert.Equal("/builder", response.Headers.Location?.OriginalString);

        var hamper = await HamperAsync(Token(response));
        Assert.Equal(500_000, hamper.BudgetVnd);
        Assert.Null(hamper.DeliveryDate);
        Assert.Equal("hard-bow", hamper.PackagingId);
        Assert.Equal(["hat-dieu-rang-muoi", "mut-gung", "tra-sen"], hamper.Items.Select(l => l.Product!.Slug).Order());
    }

    [Fact]
    public async Task With_items_in_the_box_the_page_asks_first_and_names_the_budget_raise_and_the_kept_date()
    {
        var visitor = await VisitorWithBoxAsync("300000");
        var html = await visitor.PageAsync("/dip/tet?hop=sum-vay");
        var ask = Regex.Match(html, @"<div class=""confirm"" id=""thay-sum-vay""[\s\S]*?</div> </div>").Value;
        Assert.Contains("Hộp của bạn đang có 1 món. Chọn <strong>Hộp Sum Vầy</strong> sẽ thay các món và kiểu đóng gói bằng của hộp này.", ask);
        Assert.Contains("Ngân sách của bạn (300.000đ) thấp hơn hộp này, nên sẽ được nâng lên 500.000đ.", ask);
        Assert.Contains($"Ngày giao {TestDates.Delivery:dd/MM/yyyy} vẫn được giữ.", ask);
        Assert.Contains("autofocus>Giữ hộp của tôi</button>", ask);
        // The card's button only opens the question.
        Assert.Contains("popovertarget=\"thay-sum-vay\">Chọn hộp này</button>", html);
    }

    [Fact]
    public async Task Without_saying_replace_a_box_with_items_is_left_alone()
    {
        var visitor = await VisitorWithBoxAsync("300000");
        var token = Token(await visitor.PostAsync("/builder", new() { ["budget"] = "300000", ["deliveryDate"] = Iso(TestDates.Delivery) }));
        var response = await visitor.PostAsync("/dip/dung-hop", new() { ["slug"] = "sum-vay", ["from"] = "tet" });
        Assert.Equal("/dip/tet?hop=sum-vay#occ-slip", response.Headers.Location?.OriginalString);

        var hamper = await HamperAsync(token);
        Assert.Equal(["tra-lai"], hamper.Items.Select(l => l.Product!.Slug));
        Assert.Equal(300_000, hamper.BudgetVnd);
    }

    [Fact]
    public async Task Replacing_puts_in_the_hamper_raises_a_lower_budget_and_keeps_the_date()
    {
        var visitor = await VisitorWithBoxAsync("300000");
        var token = Token(await visitor.PostAsync("/builder", new() { ["budget"] = "300000", ["deliveryDate"] = Iso(TestDates.Delivery) }));
        var response = await visitor.PostAsync("/dip/dung-hop", new() { ["slug"] = "sum-vay", ["from"] = "tet", ["replace"] = "true" });
        Assert.Equal("/builder/chon-mon#chon-mon", response.Headers.Location?.OriginalString);

        var hamper = await HamperAsync(token);
        Assert.Equal(["hat-dieu-rang-muoi", "mut-gung", "tra-sen"], hamper.Items.Select(l => l.Product!.Slug).Order());
        Assert.Equal(500_000, hamper.BudgetVnd);
        Assert.Equal(TestDates.Delivery, hamper.DeliveryDate);
        Assert.Equal("hard-bow", hamper.PackagingId);
    }

    [Fact]
    public async Task A_higher_budget_is_kept_and_quantities_come_from_the_hamper()
    {
        var visitor = await VisitorWithBoxAsync("20000000");
        var token = Token(await visitor.PostAsync("/builder", new() { ["budget"] = "20000000", ["deliveryDate"] = Iso(TestDates.Delivery) }));
        await visitor.PostAsync("/dip/dung-hop", new() { ["slug"] = "truong-tho", ["from"] = "tet", ["replace"] = "true" });

        var hamper = await HamperAsync(token);
        Assert.Equal(20_000_000, hamper.BudgetVnd);
        Assert.Equal(2, hamper.Items.Single(l => l.Product!.Slug == "yen-sao-100g").Quantity);
    }

    // Decision 2026-12-19 (builder mockup app.js line 158): sum-vay costs 460.000đ in all (its tier is 500.000đ). A budget of
    // 480.000đ already holds it, so it is kept as typed, not raised to the tier.
    [Fact]
    public async Task A_budget_the_hamper_fits_in_is_kept_even_under_the_hamper_tier()
    {
        var visitor = await VisitorWithBoxAsync("480000");
        var token = Token(await visitor.PostAsync("/builder", new() { ["budget"] = "480000", ["deliveryDate"] = Iso(TestDates.Delivery) }));
        await visitor.PostAsync("/dip/dung-hop", new() { ["slug"] = "sum-vay", ["from"] = "tet", ["replace"] = "true" });

        Assert.Equal(480_000, (await HamperAsync(token)).BudgetVnd);
    }

    [Fact]
    public async Task A_hamper_with_an_item_short_is_listed_with_its_button_off_and_cannot_be_used()
    {
        await fixture.WithDbAsync(db => db.Products.Where(p => p.Slug == "yen-sao-50g").ExecuteUpdateAsync(s => s.SetProperty(p => p.Stock, 0)));
        try
        {
            var visitor = NewVisitor();
            // The card looks like any other; its slip has the reason and the button off.
            var html = await visitor.PageAsync("/dip/tet?hop=yen-xuan");
            Assert.Contains("Yến sào tinh chế 50 g đang hết hàng. Bạn vẫn có thể tự tạo hộp với các món còn lại.", html);
            Assert.Matches(@"<button type=""button"" class=""btn hamper__use"" disabled aria-describedby=""hop-yen-xuan-slip-ly-do"">Tạm chưa chọn được</button>", SlipOf(html));
            Assert.DoesNotContain("đang hết hàng", GridOf(html));

            var response = await visitor.PostAsync("/dip/dung-hop", new() { ["slug"] = "yen-xuan", ["from"] = "tet" });
            Assert.Equal("/dip/tet?hop=yen-xuan#occ-slip", response.Headers.Location?.OriginalString);
            Assert.False(response.Headers.Contains("Set-Cookie") && Token(response).Length > 0, "no hamper was made");
        }
        finally
        {
            await fixture.WithDbAsync(db => db.Products.Where(p => p.Slug == "yen-sao-50g").ExecuteUpdateAsync(s => s.SetProperty(p => p.Stock, 15)));
        }
    }

    [Fact]
    public async Task The_way_back_comes_from_the_hampers_own_occasions_not_from_the_request()
    {
        var visitor = await VisitorWithBoxAsync("300000");
        var response = await visitor.PostAsync("/dip/dung-hop", new() { ["slug"] = "hoa-giay", ["from"] = "https://example.com" });
        // Not from the request: the first of the hamper's own occasions in the site's order (8/3 comes before 20/11).
        Assert.Equal("/dip/phu-nu?hop=hoa-giay#occ-slip", response.Headers.Location?.OriginalString);
        response = await visitor.PostAsync("/dip/dung-hop", new() { ["slug"] = "hoa-giay", ["from"] = "20-11" });
        Assert.Equal("/dip/20-11?hop=hoa-giay#occ-slip", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task An_unknown_hamper_is_a_404_and_a_replace_that_is_not_true_or_false_is_a_400()
    {
        var visitor = NewVisitor();
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.PostAsync("/dip/dung-hop", new() { ["slug"] = "khong-co" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await visitor.PostAsync("/dip/dung-hop", new() { ["slug"] = "an-khang", ["replace"] = "co" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await visitor.PostAsync("/dip/dung-hop", new() { ["slug"] = "an-khang" }, withToken: false)).StatusCode);
    }

    [Fact]
    public void Short_budgets_read_in_millions_from_one_million()
    {
        Assert.Equal(["300.000đ", "500.000đ", "800.000đ", "1 triệu", "2 triệu", "5 triệu", "10 triệu"], BudgetTiers.All.Select(Peekbox.Web.Formatting.Vnd.Short));
        Assert.Equal("1.500.000đ", Peekbox.Web.Formatting.Vnd.Short(1_500_000));
    }
}
