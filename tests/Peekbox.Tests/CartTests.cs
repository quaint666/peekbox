using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Peekbox.Web.Data;
using Peekbox.Web.Services;

using static Peekbox.Tests.TestDates;

namespace Peekbox.Tests;

// The cart (F37, F39, F40), "Thêm vào giỏ hàng" (F36) and the header's count. The cart is the visitor's hamper once it
// holds an item (decision 2026-11-16). Budget 500.000đ, delivery 15/01/2027. Amounts are written out on purpose.
// Seed: Trà sen 180.000, Hạt điều rang muối 150.000, Mứt gừng 90.000 (expires 31/03/2027); hard box with bow 40.000.
[Collection(DatabaseCollection.Name)]
public class CartTests(PeekboxFixture fixture)
{
    private static readonly DateOnly Delivery = new(2027, 1, 15);

    private async Task<Visitor> VisitorAsync(DateOnly? delivery, params (string Slug, int Quantity)[] lines)
    {
        var token = Guid.NewGuid().ToString("N");
        await fixture.WithDbAsync(db =>
        {
            db.Hampers.Add(new Hamper { Token = token, BudgetVnd = 500_000, DeliveryDate = delivery, CreatedAt = TestClock.Instance.GetUtcNow(), UpdatedAt = TestClock.Instance.GetUtcNow() });
            return db.SaveChangesAsync();
        });
        var visitor = new Visitor(fixture.Client(), token);
        foreach (var (slug, quantity) in lines)
        {
            await visitor.PostAsync("/builder/quantity", new() { ["slug"] = slug, ["quantity"] = quantity.ToString(CultureInfo.InvariantCulture) });
        }

        return visitor;
    }

    private Task SetDeliveryAsync(Visitor visitor, DateOnly date) =>
        fixture.WithDbAsync(db => db.Hampers.Where(h => h.Token == visitor.HamperToken).ExecuteUpdateAsync(s => s.SetProperty(h => h.DeliveryDate, date)));

    private static string CartLink(string html) => Regex.Match(html, @"<a class=""cart-link""[\s\S]*?</a>").Value;

    private static string Summary(string html) => Regex.Match(html, @"<aside class=""cart-summary""[\s\S]*?</aside>").Value;

    private static string Bar(string html) => Regex.Match(html, @"<div class=""cart-bar""[\s\S]*?</div>").Value;

    private const string ToCheckout = "href=\"/checkout\">Tiếp tục đặt hàng</a>";

    // What a visitor reads: tags gone, entities decoded, one space between words.
    private static string Words(string html) => Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]+>", " ")), @"\s+", " ").Trim();

    [Fact]
    public async Task Without_a_hamper_the_cart_is_empty_and_the_header_says_0()
    {
        var html = await new Visitor(fixture.Client(), null).PageAsync("/cart");

        Assert.Contains("<title>Giỏ hàng · Peekbox</title>", html);
        var page = Words(Regex.Match(html, @"<div class=""container wide cart"">[\s\S]*?</main>").Value);
        Assert.Contains("Giỏ hàng chưa có hộp quà nào", page);
        Assert.Contains("Bạn đặt ngân sách, rồi tự chọn từng món hoặc chọn một hộp có sẵn.", page);
        Assert.Contains("href=\"/builder\">Tạo hộp quà</a>", html);
        Assert.Contains("href=\"/#cho-tung-dip\">Xem hộp quà có sẵn</a>", WebUtility.HtmlDecode(html));
        Assert.DoesNotContain("Giáng sinh", page);   // one season is never typed into the empty cart
        Assert.DoesNotContain("Mã giảm giá", page);
        var link = CartLink(html);
        Assert.Contains("aria-label=\"Giỏ hàng, trống\" aria-current=\"page\"", link);
        Assert.Contains("<span class=\"cart-link__text\">Giỏ hàng (0)</span>", link);
    }

    [Fact]
    public async Task A_hamper_without_items_is_an_empty_cart()
    {
        var html = await (await VisitorAsync(Delivery)).PageAsync("/cart");

        Assert.Contains("Giỏ hàng chưa có hộp quà nào", WebUtility.HtmlDecode(html));
        Assert.Contains("Giỏ hàng (0)", CartLink(html));
    }

    [Fact]
    public async Task Once_the_hamper_holds_an_item_every_header_counts_it()
    {
        var visitor = await VisitorAsync(Delivery, ("tra-sen", 1));

        foreach (var path in new[] { "/", "/builder", "/items/tra-sen" })
        {
            var link = CartLink(await visitor.PageAsync(path));
            Assert.Contains("aria-label=\"Giỏ hàng, 1 hộp\">", link);   // not the current page here
            Assert.Contains("<span class=\"cart-link__text\">Giỏ hàng (1)</span>", link);
        }
    }

    [Fact]
    public async Task The_cart_shows_the_box_and_its_totals_and_leads_to_checkout()
    {
        var visitor = await VisitorAsync(Delivery, ("tra-sen", 1), ("hat-dieu-rang-muoi", 1), ("mut-gung", 1));
        await visitor.PostAsync("/builder/packaging", new() { ["packaging"] = "hard-bow" });

        var html = await visitor.PageAsync("/cart");

        Assert.Contains("aria-label=\"Giỏ hàng, 1 hộp\" aria-current=\"page\"", CartLink(html));
        var page = Words(Regex.Match(html, @"<div class=""container wide cart"">[\s\S]*?</main>").Value);
        Assert.Contains("Giao thứ Sáu 15/01/2027 Ngân sách 500.000đ", page);
        // The rows are read-only: "Sửa hộp" goes to the review page, where the lines change.
        Assert.Contains("href=\"/builder/review\">Sửa hộp</a>", WebUtility.HtmlDecode(html));
        Assert.DoesNotContain("action=\"/builder/quantity", html);
        Assert.Equal(3, Regex.Matches(page, "Số lượng: 1 ").Count);
        Assert.Contains("Trà sen", page);
        Assert.Contains("HSD 03/2027", page);
        var pack = WebUtility.HtmlDecode(Regex.Match(html, @"<div class=""cart-pack"">[\s\S]*?</div>\s*</section>").Value);
        Assert.Contains("src=\"/images/packaging/", pack);
        Assert.Contains("Hộp cứng có nơ", Words(pack));
        Assert.Contains("40.000đ", Words(pack));
        Assert.Contains("href=\"/builder/chon-mon#dong-goi\"", pack);

        var summary = Words(Summary(html));
        Assert.Contains("Tổng tiền 3 món 420.000đ Hộp cứng có nơ 40.000đ", summary);
        Assert.Contains("Phí giao hàng Chọn phường để xem", summary);
        Assert.Contains("Tạm tính 460.000đ Đã gồm thuế. Phí giao hàng không tính vào ngân sách. Tiếp tục đặt hàng", summary);
        Assert.Contains(ToCheckout, WebUtility.HtmlDecode(Summary(html)));
        Assert.Contains(ToCheckout, WebUtility.HtmlDecode(Bar(html)));
        Assert.DoesNotContain("cart-reason", html);
        Assert.DoesNotContain("class=\"breadcrumb", html);
        // "Xóa hộp" asks first: a popover, whose form posts to /cart/clear and comes back to the cart.
        Assert.Contains("popovertarget=\"xoa-hop\">", html);
        Assert.Matches(@"id=""xoa-hop"" popover[\s\S]*?action=""/cart/clear""[\s\S]*?name=""from"" value=""cart""", html);
    }

    // Wave 5: the delivery fee before checkout, by the ward picked in the summary (Bloomy's ring fees: 25.000, 35.000, 45.000).
    [Theory]
    [InlineData(1, 25_000, 485_000)]
    [InlineData(2, 35_000, 495_000)]
    [InlineData(3, 45_000, 505_000)]
    public async Task A_ward_picked_in_the_cart_shows_its_fee_and_the_total_with_it_and_carries_to_checkout(int ring, int fee, int total)
    {
        var ward = await fixture.WithDbAsync(db => db.Wards.AsNoTracking().OrderBy(w => w.SortOrder).FirstAsync(w => w.Ring == ring));
        var visitor = await VisitorAsync(Delivery, ("tra-sen", 1), ("hat-dieu-rang-muoi", 1), ("mut-gung", 1));
        await visitor.PostAsync("/builder/packaging", new() { ["packaging"] = "hard-bow" });

        var html = System.Net.WebUtility.HtmlDecode(await visitor.PageAsync($"/cart?ward={ward.Id}"));
        var summary = Summary(html);

        Assert.Contains($"Phí giao hàng {fee / 1000}.000đ", Words(summary));
        Assert.Contains($"Tổng cộng {total / 1000}.000đ", Words(summary));
        Assert.Contains($"<option value=\"{ward.Id}\" selected=\"selected\">{ward.Name}</option>", html);
        Assert.DoesNotContain("Chọn phường để xem", html);
        var checkout = $"href=\"/checkout?ward={ward.Id}\">Tiếp tục đặt hàng</a>";
        Assert.Contains(checkout, summary);
        Assert.Contains(checkout, Bar(html));
        Assert.Contains($"Tổng cộng {total / 1000}.000đ", Words(Bar(html)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("?ward=")]
    [InlineData("?ward=0")]
    [InlineData("?ward=999999")]
    [InlineData("?ward=abc")]
    public async Task No_ward_or_one_that_is_not_a_ward_shows_no_fee_and_the_plain_total(string query)
    {
        var visitor = await VisitorAsync(Delivery, ("tra-sen", 1), ("hat-dieu-rang-muoi", 1), ("mut-gung", 1));
        await visitor.PostAsync("/builder/packaging", new() { ["packaging"] = "hard-bow" });

        var html = System.Net.WebUtility.HtmlDecode(await visitor.PageAsync("/cart" + query));

        Assert.Contains("Phí giao hàng Chọn phường để xem", Words(Summary(html)));
        Assert.Contains("Tạm tính 460.000đ", Words(Summary(html)));
        Assert.Contains("<option value=\"\" selected=\"selected\">Chọn phường</option>", html);
        Assert.Contains(ToCheckout, Summary(html));
        Assert.Equal(await fixture.WithDbAsync(db => db.Wards.CountAsync()) + 1, Regex.Matches(Regex.Match(html, @"<select class=""input"" id=""cart-ward""[\s\S]*?</select>").Value, "<option").Count);
        Assert.Contains("<noscript><button type=\"submit\" class=\"btn btn--outline\">Xem phí giao hàng</button></noscript>", html);
    }

    [Fact]
    public async Task Them_vao_gio_hang_checks_the_box_again_and_opens_the_cart()
    {
        var ready = await VisitorAsync(Delivery, ("tra-sen", 1));
        Assert.Equal("/cart", (await ready.PostAsync("/cart/add")).Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.BadRequest, (await ready.PostAsync("/cart/add", withToken: false)).StatusCode);

        var empty = await VisitorAsync(Delivery);
        Assert.Equal("/builder", (await empty.PostAsync("/cart/add")).Headers.Location?.OriginalString);

        var stale = await VisitorAsync(Delivery, ("tra-sen", 1), ("mut-gung", 1));
        await SetDeliveryAsync(stale, new DateOnly(2027, 3, 28));   // Mứt gừng expires 31/03/2027
        Assert.Equal("/builder/review", (await stale.PostAsync("/cart/add")).Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Xoa_hop_takes_the_items_and_packaging_out_and_keeps_the_budget_and_date()
    {
        var visitor = await VisitorAsync(Delivery, ("tra-sen", 2));
        await visitor.PostAsync("/builder/packaging", new() { ["packaging"] = "rattan" });
        await visitor.PageAsync("/cart");

        var response = await visitor.PostAsync("/cart/clear");

        Assert.Equal("/cart", response.Headers.Location?.OriginalString);
        var hamper = await fixture.WithDbAsync(db => db.Hampers.Where(h => h.Token == visitor.HamperToken)
            .Select(h => new { h.BudgetVnd, h.DeliveryDate, h.PackagingId, Lines = h.Items.Count }).SingleAsync());
        Assert.Equal((500_000L, (DateOnly?)Delivery, (string?)null, 0), (hamper.BudgetVnd, hamper.DeliveryDate, hamper.PackagingId, hamper.Lines));
        var html = await visitor.PageAsync("/cart");
        Assert.Contains("Giỏ hàng chưa có hộp quà nào", WebUtility.HtmlDecode(html));
        Assert.Contains("Giỏ hàng (0)", CartLink(html));
    }

    [Fact]
    public async Task An_item_out_of_date_is_named_in_an_alert_and_the_cart_button_is_off_until_it_goes()
    {
        var visitor = await VisitorAsync(Delivery, ("tra-sen", 1), ("mut-gung", 1));
        await SetDeliveryAsync(visitor, new DateOnly(2027, 3, 28));

        var html = WebUtility.HtmlDecode(await visitor.PageAsync("/cart"));

        Assert.Contains("Mứt gừng hết hạn trước ngày giao. Bạn bỏ món này hoặc chọn ngày giao sớm hơn nhé.", html);
        Assert.Contains("HSD 31/03/2027, hết hạn trước ngày giao", html);   // on the line itself
        Assert.Contains("action=\"/builder/review/bo-mon-het-han?from=cart\"", html);
        Assert.Contains("Bỏ món hết hạn hoặc đổi ngày giao để tiếp tục.", Words(Summary(html)));
        Assert.Matches(@"<button[^>]*disabled[^>]*>Tiếp tục đặt hàng</button>", Summary(html));
        Assert.DoesNotContain("href=\"/checkout\"", html);

        var dropped = await visitor.PostAsync("/builder/review/bo-mon-het-han?from=cart", []);
        Assert.Equal("/cart", dropped.Headers.Location?.OriginalString);   // the shopper stays on the cart

        var after = WebUtility.HtmlDecode(await visitor.PageAsync("/cart"));
        Assert.DoesNotContain("hết hạn trước ngày giao", after);
        Assert.Contains(ToCheckout, Summary(after));
    }

    [Fact]
    public async Task A_delivery_date_that_has_passed_is_the_reason_checkout_is_off()
    {
        var visitor = await VisitorAsync(Delivery, ("tra-sen", 1));
        await SetDeliveryAsync(visitor, TodayInVietnam);

        var html = await visitor.PageAsync("/cart");

        Assert.Contains("Ngày giao đã qua. Bấm Sửa hộp để chọn ngày giao mới.", Words(Summary(html)));
        Assert.DoesNotContain("href=\"/checkout\"", html);
        Assert.Equal("/builder", (await visitor.PostAsync("/cart/add")).Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task The_coupon_box_is_closed_until_a_wrong_code_and_an_applied_code_replaces_it()
    {
        var visitor = await VisitorAsync(Delivery, ("tra-sen", 2));

        var plain = await visitor.PageAsync("/cart");
        Assert.Matches(@"<details class=""cart-coupon"" id=""ma-giam-gia"">", plain);

        await visitor.PostAsync("/cart/coupon", new() { ["code"] = "KHONGCO" });
        var wrong = await visitor.PageAsync("/cart");
        Assert.Matches(@"<details class=""cart-coupon"" id=""ma-giam-gia"" open=""open"">", wrong);
        Assert.Contains("value=\"KHONGCO\"", wrong);
        Assert.Contains("role=\"alert\"", wrong);

        await visitor.PostAsync("/cart/coupon", new() { ["code"] = "CHAO10" });
        var applied = await visitor.PageAsync("/cart");
        Assert.DoesNotContain("<details", Summary(applied));
        Assert.Contains("Mã CHAO10 (giảm 10%) −36.000đ", Words(Summary(applied)));
        Assert.Contains("aria-label=\"Bỏ mã CHAO10\"", WebUtility.HtmlDecode(applied));
        Assert.Contains("Tạm tính 324.000đ", Words(Summary(applied)));

        await visitor.PostAsync("/cart/coupon/remove", []);
        Assert.Contains("Tạm tính 360.000đ", Words(Summary(await visitor.PageAsync("/cart"))));
    }

    [Fact]
    public async Task Every_state_of_the_cart_is_well_formed()
    {
        BuilderItemsTests.AssertWellFormed("empty", await (await new Visitor(fixture.Client(), null).GetAsync("/cart")).Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var visitor = await VisitorAsync(Delivery, ("tra-sen", 2), ("mut-gung", 1));
        BuilderItemsTests.AssertWellFormed("full", await (await visitor.GetAsync("/cart")).Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        await SetDeliveryAsync(visitor, new DateOnly(2027, 3, 28));
        BuilderItemsTests.AssertWellFormed("blocked", await (await visitor.GetAsync("/cart")).Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }
}
