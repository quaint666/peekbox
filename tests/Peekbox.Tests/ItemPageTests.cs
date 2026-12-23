using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Peekbox.Web.Data;
using Peekbox.Web.Services;

using static Peekbox.Tests.TestDates;

namespace Peekbox.Tests;

// The item page /items/{slug} (F26 to F28) and the links to it from the builder's cards. Budget 500.000đ, delivery
// 15/01/2027. The texts and amounts are written out on purpose: a test that worked them out with the app's own code
// would agree with a mistake in it. Trà sen: 180.000đ, 100 g, Hà Nội, expires 31/12/2027, category Trà và cà phê.
[Collection(DatabaseCollection.Name)]
public class ItemPageTests(PeekboxFixture fixture)
{
    private static readonly DateOnly Delivery = new(2027, 1, 15);
    private const string ItemPath = "/items/tra-sen";

    // "Hay đi cùng" is the page's one .item-grid. Without a base rule it is a bulleted list with one huge photo: a test host
    // cannot see layout, so this reads the rules.
    [Fact]
    public void The_goes_together_list_has_no_bullets_and_is_a_grid_at_every_width()
    {
        var css = File.ReadAllText(Path.Combine(RepoRoot.WebProject, "wwwroot", "css", "item.css"));

        Assert.Matches(@"(?m)^\.item-grid \{ display: grid;[^}]*list-style: none;", css);
        Assert.Contains(".item-grid { grid-template-columns: repeat(auto-fill, minmax(240px, 1fr));", css);
    }

    // A visitor with a cookie (or none), and the anti-forgery cookie and token of the last page read.
    private async Task<Visitor> VisitorAsync(DateOnly? delivery)
    {
        var token = Guid.NewGuid().ToString("N");
        await fixture.WithDbAsync(db =>
        {
            db.Hampers.Add(new Hamper { Token = token, BudgetVnd = 500_000, DeliveryDate = delivery, CreatedAt = TestClock.Instance.GetUtcNow(), UpdatedAt = TestClock.Instance.GetUtcNow() });
            return db.SaveChangesAsync();
        });
        return new Visitor(fixture.Client(), token);
    }

    private Task<Dictionary<string, int>> LinesAsync(Visitor visitor) =>
        fixture.WithDbAsync(db => db.HamperItems.Where(l => l.Hamper!.Token == visitor.HamperToken)
            .Select(l => new { l.Product!.Slug, l.Quantity }).ToDictionaryAsync(l => l.Slug, l => l.Quantity));

    // The action block next to the photo (up to the share block); the phone bar draws the same block again.
    private static string BuyCard(string html) => Regex.Match(html, @"<div class=""item-buy"" id=""them"">[\s\S]*?<div class=""item-share""").Value;

    // The titles of the sections in the page's main part, in order.
    private static List<string> Titles(string html) =>
        Regex.Matches(Regex.Match(html, @"<main[\s\S]*</main>").Value, @"<h2[^>]*>([^<]+)</h2>").Select(m => WebUtility.HtmlDecode(m.Groups[1].Value)).ToList();

    private static string Bar(string html) => Regex.Match(html, @"<div class=""item-bar""[\s\S]*?</div>\s*</div>\s*</main>").Value;

    private static string Text(string html) => WebUtility.HtmlDecode(Regex.Replace(html, @"\s+", " "));

    // The bar fills with what the amount beside it counts: goods and packaging (180.000 + 40.000 of 500.000). It filled with the goods
    // alone (180.000) once the budget began to cover the packaging (decision 2026-12-20), while "Còn lại" said 280.000.
    [Fact]
    public async Task The_budget_bar_counts_the_packaging_like_the_amount_left()
    {
        var visitor = await VisitorAsync(Delivery);
        await visitor.SetQuantityAsync("/builder/quantity", "tra-sen", 1);
        await visitor.PostAsync("/builder/packaging", new() { ["packaging"] = "hard-bow" });

        var card = BuyCard(await visitor.RawPageAsync(ItemPath));

        Assert.Contains("<dt>Còn lại</dt><dd>280.000đ</dd>", Text(card));
        Assert.Contains("<meter class=\"budget-meter\" min=\"0\" max=\"500000\" value=\"220000\" aria-hidden=\"true\">", card);
    }

    [Fact]
    public async Task An_unknown_item_is_a_404()
    {
        var response = await new Visitor(fixture.Client(), null).GetAsync("/items/khong-co-mon-nay");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task The_page_shows_the_item_its_facts_and_the_way_back()
    {
        var html = Text(await new Visitor(fixture.Client(), null).RawPageAsync(ItemPath));

        Assert.Contains("<title>Trà sen · Peekbox</title>", html);
        Assert.Contains("<li><a href=\"/builder\">Tạo hộp quà</a></li> <li><a href=\"/builder/chon-mon?category=tra-ca-phe#chon-mon\">Trà và cà phê</a></li> <li><span aria-current=\"page\">Trà sen</span></li>", html);
        Assert.Contains("<img class=\"item-photo\" src=\"/images/products/tra-sen.webp\" alt=\"Trà sen\"", html);
        Assert.Contains("<p class=\"item-tag\">Trà và cà phê</p> <h1 class=\"item-title\">Trà sen</h1> <p class=\"item-brand\">Trà Hiên Xưa</p>", html);
        Assert.Contains("<span class=\"item-price__value\">180.000đ</span><span class=\"item-price__tax\">Đã gồm thuế</span>", html);
        Assert.Contains("Trà sen đóng hộp giấy tròn.", html);
        Assert.Single(Regex.Matches(html, "<h1[ >]"));
    }

    // The facts are one list, in this order, and they replace the chips, the grey note and the "Thông tin chi tiết" table.
    [Fact]
    public async Task The_facts_are_one_list_of_five_in_order_with_the_allergens_among_them()
    {
        var html = Text(await new Visitor(fixture.Client(), null).RawPageAsync(ItemPath));
        var facts = Regex.Match(html, @"<dl class=""item-facts"">[\s\S]*?</dl>").Value;

        Assert.Equal(["Hạn sử dụng", "Trọng lượng", "Xuất xứ", "Thương hiệu", "Dị ứng"], Regex.Matches(facts, "<dt>([^<]+)</dt>").Select(m => m.Groups[1].Value));
        Assert.Contains("<dt>Hạn sử dụng</dt><dd>31/12/2027</dd>", facts);
        Assert.Contains("<dt>Trọng lượng</dt><dd>100 g</dd>", facts);
        Assert.Contains("<dt>Xuất xứ</dt><dd>Hà Nội</dd>", facts);
        Assert.Contains("<dt>Thương hiệu</dt><dd>Trà Hiên Xưa</dd>", facts);
        Assert.Contains("<dt>Dị ứng</dt><dd>Không có chất gây dị ứng phổ biến.</dd>", facts);
        foreach (var gone in new[] { "Thông tin chi tiết", "Hạn dùng được kiểm tra", "Thanh toán linh hoạt", "Chọn ngày giao để kiểm tra hạn dùng của món này.", "Đủ hạn cho ngày giao", "Danh mục" })
        {
            Assert.DoesNotContain(gone, html);
        }
    }

    // ---- the action block, by what the visitor has saved (state A, B, C) ----

    // A: no budget and date yet. The button goes to step 1 and step 1 returns here.
    [Fact]
    public async Task Without_a_saved_budget_and_date_the_page_asks_for_them_and_step_1_returns_here()
    {
        var html = Text(await new Visitor(fixture.Client(), null).RawPageAsync(ItemPath));
        var card = BuyCard(html);

        Assert.Contains(">Đặt ngân sách và ngày giao</a>", card);
        Assert.Contains("href=\"/builder?from=item&on=tra-sen\"", card);
        Assert.Contains("Cần làm một lần trước khi thêm món. Xong, bạn quay lại đúng món này.", card);
        Assert.DoesNotContain("Lưu ngân sách và ngày giao để thêm món.", html);
        Assert.DoesNotContain("/builder/quantity", html);
        Assert.DoesNotContain("Hộp của bạn còn", html);
    }

    // The saved date has passed: the same as no hamper at all (the page cannot check the item against a day that is gone).
    [Fact]
    public async Task A_saved_date_that_has_passed_asks_again_like_no_budget_at_all()
    {
        var html = Text(await (await VisitorAsync(TodayInVietnam)).RawPageAsync(ItemPath));

        Assert.Contains("href=\"/builder?from=item&on=tra-sen\"", BuyCard(html));
        Assert.DoesNotContain("/builder/quantity", html);
    }

    // B: a box and the item is in date: what is left, the day, and the add control.
    [Fact]
    public async Task With_a_box_and_an_item_in_date_the_page_says_what_is_left_and_the_day_and_can_add()
    {
        var html = Text(await (await VisitorAsync(Delivery)).RawPageAsync(ItemPath));
        var card = BuyCard(html);

        Assert.Contains("Hộp của bạn còn 500.000đ, giao 15/01/2027. Món này còn hạn đến ngày giao.", card);
        Assert.Contains("<div class=\"box-sums__row box-sums__row--left\"><dt>Còn lại</dt><dd>500.000đ</dd></div>", card);
        Assert.Contains("action=\"/builder/quantity?from=item\"", card);
        Assert.Contains("aria-label=\"Thêm Trà sen vào hộp\" data-qty-step=\"add\">Thêm vào hộp quà</button>", card);
        Assert.DoesNotContain("Đặt ngân sách và ngày giao", card);
        Assert.Contains("data-qty-step=\"add\">Thêm vào hộp quà</button>", Bar(html));   // the phone bar has the same block
    }

    // A candle has no expiry date: the facts say so and the block does not claim a date check.
    [Fact]
    public async Task An_item_with_no_expiry_date_says_so_and_has_no_date_sentence()
    {
        var html = Text(await (await VisitorAsync(Delivery)).RawPageAsync("/items/nen-thom"));
        var card = BuyCard(html);

        Assert.Contains("<dt>Hạn sử dụng</dt><dd>Không có hạn dùng</dd>", html);
        Assert.Contains("Hộp của bạn còn 500.000đ, giao 15/01/2027.", card);
        Assert.DoesNotContain("còn hạn đến ngày giao", html);
        Assert.Contains("aria-label=\"Thêm Nến thơm vào hộp\" data-qty-step=\"add\">Thêm vào hộp quà</button>", card);
    }

    [Fact]
    public async Task Adding_from_the_item_page_comes_back_to_it_with_the_pill()
    {
        var visitor = await VisitorAsync(Delivery);
        await visitor.RawPageAsync(ItemPath);

        var response = await visitor.SetQuantityAsync("/builder/quantity?from=item", "tra-sen", 1);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/items/tra-sen#them", response.Headers.Location?.OriginalString);
        Assert.Equal(new Dictionary<string, int> { ["tra-sen"] = 1 }, await LinesAsync(visitor));

        var card = BuyCard(Text(await visitor.RawPageAsync(ItemPath)));
        Assert.Contains("<span class=\"qty__count\">1</span>", card);
        Assert.Contains("name=\"quantity\" value=\"0\" aria-label=\"Bớt một Trà sen\"", card);
        Assert.Contains("<span>Đã có trong hộp</span> <strong>180.000đ</strong>", card);
        Assert.Contains("<dt>Còn lại</dt><dd>320.000đ</dd>", card);
        Assert.DoesNotContain(">Thêm vào hộp quà</button>", card);

        await visitor.SetQuantityAsync("/builder/quantity?from=item", "tra-sen", 0);
        Assert.Empty(await LinesAsync(visitor));
    }

    // "from" names a place (ReturnTo), never an address: anything else is refused, so it cannot send anyone elsewhere.
    [Theory]
    [InlineData("https://example.com")]
    [InlineData("//example.com")]
    [InlineData("elsewhere")]
    public async Task Any_other_from_is_refused(string from)
    {
        var visitor = await VisitorAsync(Delivery);
        await visitor.RawPageAsync(ItemPath);

        var response = await visitor.SetQuantityAsync("/builder/quantity?from=" + Uri.EscapeDataString(from), "tra-sen", 1);

        Assert.Equal(System.Net.HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(response.Headers.Location);
    }

    // C: the item expires before the box's delivery day. Both days are in the red text; no add control; the link changes the day
    // and step 1 returns here.
    [Fact]
    public async Task An_item_that_expires_before_the_delivery_day_says_both_days_and_offers_to_change_the_day()
    {
        var html = Text(await (await VisitorAsync(Delivery)).RawPageAsync("/items/banh-quy-bo"));   // expires 10/01/2027
        var card = BuyCard(html);

        Assert.Contains("Món này hết hạn ngày 10/01/2027, trước ngày giao 15/01/2027 của hộp bạn. Bạn chọn ngày giao sớm hơn hoặc đổi món khác nhé.", card);
        Assert.Contains("href=\"/builder?from=item&on=banh-quy-bo\">Đổi ngày giao</a>", card);
        Assert.DoesNotContain("data-qty-step", card);
        Assert.DoesNotContain("/builder/quantity", card);
        Assert.DoesNotContain("Hộp của bạn còn", card);
        Assert.DoesNotContain("data-qty-step", Bar(html));
    }

    // Banh quy bo expires 10/01/2027. Delivery on 07/01 is before that day, but the shop wants 7 spare days after delivery: the red line
    // must not say "before the delivery day" there, because the expiry is after it.
    [Fact]
    public async Task An_item_that_expires_inside_the_spare_days_after_delivery_does_not_say_it_expires_before_the_delivery_day()
    {
        var html = Text(await (await VisitorAsync(new DateOnly(2027, 1, 7))).RawPageAsync("/items/banh-quy-bo"));
        var card = BuyCard(html);

        Assert.Contains("Món này hết hạn ngày 10/01/2027, sát ngày giao 07/01/2027 của hộp bạn. Cần còn hạn thêm 7 ngày sau ngày giao. Bạn chọn ngày giao sớm hơn hoặc đổi món khác nhé.", card);
        Assert.DoesNotContain("trước ngày giao", card);
        Assert.Contains("href=\"/builder?from=item&on=banh-quy-bo\">Đổi ngày giao</a>", card);
        Assert.DoesNotContain("data-qty-step", card);
    }

    [Fact]
    public async Task A_sold_out_item_still_has_its_page_says_so_and_has_no_add_control()
    {
        var stockBefore = await fixture.WithDbAsync(db => db.Products.Where(p => p.Slug == "tra-sen").Select(p => p.Stock).SingleAsync());
        await SetStockAsync("tra-sen", 0);
        try
        {
            foreach (var visitor in new[] { await VisitorAsync(Delivery), new Visitor(fixture.Client(), null) })
            {
                var card = BuyCard(Text(await visitor.RawPageAsync(ItemPath)));

                Assert.Contains("Hết hàng. Món này tạm thời không đặt được.", card);
                Assert.DoesNotContain("data-qty-step", card);
                Assert.DoesNotContain("/builder/quantity", card);
            }
        }
        finally
        {
            await SetStockAsync("tra-sen", stockBefore);
        }
    }

    [Fact]
    public async Task On_the_builder_the_photo_and_the_name_link_to_the_item_page_and_only_the_name_is_in_the_tab_order()
    {
        var visitor = await VisitorAsync(Delivery);
        var response = await visitor.GetAsync("/builder/chon-mon");
        var html = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Contains("<a class=\"item-card__photo\" href=\"/items/tra-sen\" tabindex=\"-1\" aria-hidden=\"true\"><img class=\"item-card__img\"", html);
        Assert.Contains("<h3 class=\"item-card__name\"><a class=\"item-card__link\" href=\"/items/tra-sen\">", html);
    }

    [Fact]
    public async Task Every_state_of_the_page_is_well_formed()
    {
        BuilderItemsTests.AssertWellFormed("no hamper", await new Visitor(fixture.Client(), null).RawPageAsync(ItemPath));
        var visitor = await VisitorAsync(Delivery);
        BuilderItemsTests.AssertWellFormed("can add", await visitor.RawPageAsync(ItemPath));
        await visitor.SetQuantityAsync("/builder/quantity?from=item", "tra-sen", 1);
        BuilderItemsTests.AssertWellFormed("in the box", await visitor.RawPageAsync(ItemPath));
        BuilderItemsTests.AssertWellFormed("expires before the day", await visitor.RawPageAsync("/items/banh-quy-bo"));
    }

    private Task SetStockAsync(string slug, int stock) =>
        fixture.WithDbAsync(db => db.Products.Where(p => p.Slug == slug).ExecuteUpdateAsync(s => s.SetProperty(p => p.Stock, stock)));

    // ---- sections one after another instead of tabs (decision 2026-12-21; F66) ----

    [Fact]
    public async Task The_sections_follow_one_another_in_this_order_each_with_its_own_address_and_there_are_no_tabs()
    {
        var html = Text(await new Visitor(fixture.Client(), null).RawPageAsync(ItemPath));

        Assert.Equal(["Mô tả", "Thành phần và bảo quản", "Giao hàng và đổi trả", "Đánh giá", "Đã xem gần đây"], Titles(html));
        foreach (var id in new[] { "mo-ta", "thanh-phan", "giao-hang", "danh-gia" })
        {
            Assert.Single(Regex.Matches(html, $" id=\"{id}\""));
        }

        Assert.DoesNotContain("name=\"item-tab\"", html);
        Assert.DoesNotContain("Thông tin chi tiết", html);
        Assert.Contains("Trà sen đóng hộp giấy tròn.", Regex.Match(html, @"<section[^>]* id=""mo-ta""[\s\S]*?</section>").Value);
        BuilderItemsTests.AssertWellFormed("item with sections", html);
    }

    [Fact]
    public async Task Hay_di_cung_comes_after_the_four_sections_and_before_the_recently_viewed_strip()
    {
        var html = Text(await (await VisitorAsync(Delivery)).RawPageAsync(ItemPath));

        Assert.Equal(["Mô tả", "Thành phần và bảo quản", "Giao hàng và đổi trả", "Đánh giá", "Hay đi cùng", "Đã xem gần đây"], Titles(html));
    }

    [Fact]
    public async Task The_safety_section_has_ingredients_allergens_storage_and_the_date_with_a_note_that_they_are_samples()
    {
        var html = Text(await new Visitor(fixture.Client(), null).RawPageAsync(ItemPath));
        var section = Regex.Match(html, @"<section[^>]* id=""thanh-phan""[\s\S]*?</section>").Value;

        Assert.Contains("<dt>Thành phần</dt><dd>Lá trà hoặc hạt cà phê, có thể ướp hương hoa tự nhiên (tùy loại).</dd>", section);
        Assert.Contains("<dt>Chất gây dị ứng</dt><dd>Không có chất gây dị ứng phổ biến.</dd>", section);
        Assert.Contains("<dt>Bảo quản</dt><dd>Giữ kín, nơi khô ráo, tránh ẩm và mùi mạnh.</dd>", section);
        Assert.Contains("<dt>Cập nhật lần cuối</dt><dd>22/11/2026</dd>", section);
        Assert.Contains("Thông tin mẫu theo nhóm món, chưa phải thông tin riêng của sản phẩm này. Xem bao bì khi nhận hàng.", section);
    }

    [Fact]
    public async Task The_delivery_section_says_the_windows_and_the_fees_from_the_shops_own_numbers_and_points_to_the_terms_for_returns()
    {
        var html = Text(await new Visitor(fixture.Client(), null).RawPageAsync(ItemPath));
        var section = Regex.Match(html, @"<section[^>]* id=""giao-hang""[\s\S]*?</section>").Value;

        foreach (var window in Peekbox.Web.Services.DeliveryWindows.All)
        {
            Assert.Contains(Peekbox.Web.Services.DeliveryWindows.Label(window), section);
        }

        Assert.Contains("25.000đ, 35.000đ, 45.000đ tùy phường nhận hàng", section);
        Assert.Contains("href=\"/cart\">giỏ hàng</a>", section);
        Assert.Contains("href=\"/legal#dieu-khoan\">Điều khoản</a>", section);
    }

    // The empty states: no reviews yet, and a form that is closed until the visitor asks for it.
    [Fact]
    public async Task An_item_with_no_reviews_says_so_and_keeps_the_review_form_closed()
    {
        var slug = await fixture.WithDbAsync(db => db.Products.AsNoTracking().Where(p => !db.Reviews.Any(r => r.ProductId == p.Id)).OrderBy(p => p.Id).Select(p => p.Slug).FirstAsync());

        var html = Text(await new Visitor(fixture.Client(), null).RawPageAsync("/items/" + slug));
        var section = Regex.Match(html, @"<section[^>]* id=""danh-gia""[\s\S]*?</section>").Value;

        Assert.Contains("Chưa có đánh giá nào.", section);
        Assert.Matches(@"<details(?![^>]* open)[^>]*> <summary[^>]*>Viết đánh giá</summary>", section);
        Assert.Contains("<form class=\"reviews__form\"", section);
    }

    // A refused form comes back open, with what the visitor typed, so they see the message beside the fields.
    [Fact]
    public async Task A_refused_review_comes_back_with_the_form_open_and_what_was_typed()
    {
        var visitor = new Visitor(fixture.Client());
        await visitor.RawPageAsync(ItemPath);

        var response = await visitor.PostAsync(ItemPath + "/review", new() { ["number"] = "PEEK999999", ["phone"] = "0900000000", ["rating"] = "5", ["name"] = "Lan A.", ["text"] = "Rất ngon" });
        var html = Text(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Matches(@"<details[^>]* open[^>]*> <summary[^>]*>Viết đánh giá</summary>", html);
        Assert.Contains("Không tìm thấy đơn đã giao nào khớp", html);
        Assert.Contains("value=\"PEEK999999\"", html);
    }

    [Fact]
    public async Task An_item_that_is_not_food_has_no_ingredients_line()
    {
        var slug = await fixture.WithDbAsync(db => db.Products.AsNoTracking().Where(p => p.CategoryId == "qua-khong-an").Select(p => p.Slug).FirstAsync());

        var html = Text(await new Visitor(fixture.Client(), null).RawPageAsync("/items/" + slug));

        Assert.DoesNotContain("<dt>Thành phần</dt>", html);
        Assert.Contains("<dt>Chất gây dị ứng</dt>", html);
        Assert.Contains("<dt>Bảo quản</dt>", html);
    }

    [Fact]
    public async Task Every_category_of_the_seed_has_its_own_text_and_the_others_say_nothing_that_could_be_wrong()
    {
        var categories = await fixture.WithDbAsync(db => db.Categories.AsNoTracking().Select(c => c.Id).ToListAsync());

        Assert.NotEmpty(categories);
        Assert.All(categories, id => Assert.Contains(id, ItemDetails.Categories));
        Assert.All(ItemDetails.Categories, id => Assert.False(string.IsNullOrWhiteSpace(ItemDetails.For(id).Allergens + ItemDetails.For(id).Storage)));
        Assert.Equal("Xem trên bao bì khi nhận hàng.", ItemDetails.For("a-new-category").Allergens);
    }
    [Fact]
    public async Task The_page_names_its_item_for_the_recently_viewed_strip_and_starts_with_it_hidden()
    {
        var html = Text(await new Visitor(fixture.Client(), null).RawPageAsync(ItemPath));

        // The strip is filled by recent.ts from the browser's own list: the server only says which item this is.
        Assert.Matches(@"<section [^>]*data-recent[ >][^>]*data-slug=""tra-sen""[^>]*data-name=""Trà sen""[^>]*data-image=""/images/products/[^""]+""[^>]*data-href-prefix=""/items/""[^>]* hidden>", html);
        Assert.Contains("<h2 class=\"recent__title\" id=\"da-xem\">Đã xem gần đây</h2>", html);
        Assert.Contains("<ul class=\"recent__list\" data-recent-list></ul>", html);
        Assert.Matches(@"<script type=""module"" src=""/js/recent(\.[a-z0-9]+)?\.js", html);   // fingerprinted once the site is published
    }

    [Fact]
    public async Task A_page_that_is_not_an_item_has_no_recently_viewed_strip()
    {
        var response = await new Visitor(fixture.Client(), null).GetAsync("/");

        var html = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.DoesNotContain("data-recent", html);
        Assert.DoesNotContain("recent.js", html);
    }
}
