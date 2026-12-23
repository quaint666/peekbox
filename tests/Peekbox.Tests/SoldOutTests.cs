using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Peekbox.Web.Data;

using static Peekbox.Tests.TestDates;

namespace Peekbox.Tests;

// The sold-out page (F50) and its replacements: an item runs out between the cart and the order button. Budget 500.000đ, hard
// box with bow 40.000đ. Trà sen 180.000đ. Bánh pía mini (120.000đ) is the one that sells out; its group is the cakes.
[Collection(DatabaseCollection.Name)]
public class SoldOutTests(PeekboxFixture fixture)
{
    // Places an order with Bánh pía mini's stock gone, and gives the visitor standing on the sold-out page.
    private async Task<Visitor> SoldOutVisitorAsync(int teas)
    {
        var token = Guid.NewGuid().ToString("N");
        await fixture.WithDbAsync(async db =>
        {
            var hamper = new Hamper
            {
                Token = token, BudgetVnd = 500_000, DeliveryDate = Delivery, PackagingId = "hard-bow",
                CreatedAt = TestClock.Instance.GetUtcNow(), UpdatedAt = TestClock.Instance.GetUtcNow(),
            };
            foreach (var (slug, quantity) in new[] { ("tra-sen", teas), ("banh-pia", 1) }.Where(l => l.Item2 > 0))
            {
                var product = await db.Products.SingleAsync(p => p.Slug == slug);
                hamper.Items.Add(new HamperItem { ProductId = product.Id, Quantity = quantity });
            }

            db.Hampers.Add(hamper);
            return await db.SaveChangesAsync();
        });
        var visitor = new Visitor(fixture.Client(), token);
        await visitor.PageAsync("/checkout");
        var ward = await fixture.WithDbAsync(db => db.Wards.AsNoTracking().OrderBy(w => w.SortOrder).FirstAsync(w => w.Ring == 1));
        await fixture.WithDbAsync(db => db.Products.Where(p => p.Slug == "banh-pia").ExecuteUpdateAsync(s => s.SetProperty(p => p.Stock, 0)));
        var response = await visitor.PostAsync("/checkout", new()
        {
            ["senderName"] = "Nguyễn Văn A", ["senderPhone"] = "0900000000", ["recipientName"] = "Trần Thị B", ["recipientPhone"] = "0900111111",
            ["ward"] = ward.Id.ToString(CultureInfo.InvariantCulture), ["street"] = "12 đường mẫu", ["window"] = "Morning", ["payment"] = "CashOnDelivery",
        });
        Assert.Equal("/checkout/soldout", response.Headers.Location?.OriginalString);
        return visitor;
    }

    private static string Words(string html) => Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]+>", " ")), @"\s+", " ").Trim();

    private static string[] Offered(string html) => Regex.Matches(html, @"name=""slug"" value=""([^""]+)""").Select(m => m.Groups[1].Value).ToArray();

    private async Task WithStockAsync(Func<Task> test)
    {
        var stock = await fixture.WithDbAsync(db => db.Products.AsNoTracking().ToDictionaryAsync(p => p.Slug, p => p.Stock));
        try
        {
            await test();
        }
        finally
        {
            await TestOrders.RestoreStockAsync(fixture, stock);
        }
    }

    [Fact]
    public Task The_page_offers_three_of_the_same_group_that_fit_the_money_left_with_the_packaging_counted() => WithStockAsync(async () =>
    {
        var visitor = await SoldOutVisitorAsync(teas: 2);

        var html = await visitor.PageAsync("/checkout/soldout");

        var page = Words(html);
        Assert.Contains("Một món vừa hết hàng", page);
        Assert.Contains("Bánh pía mini vừa được người khác đặt hết, nên đã được bỏ khỏi hộp của bạn. Bạn chưa bị tính tiền.", page);
        Assert.Contains("Bánh pía mini Đã bỏ khỏi hộp: hết hàng 120.000đ", page);
        Assert.Contains("Tiền hàng (2 món) 360.000đ Ngân sách 500.000đ, còn 100.000đ để thêm món khác.", page);
        // 100.000đ is left (500.000 less 360.000 and the 40.000 box): the two cakes at 95.000đ, then the one at 90.000đ. Without the
        // box counted, the ones at 120.000đ would be offered.
        Assert.Equal(["banh-ngoi-hanh-nhan", "banh-quy-gung-giang-sinh", "banh-quy-trai-tim"], Offered(html));
        Assert.Contains("href=\"/checkout\">Đặt hàng với 2 món còn lại</a>", WebUtility.HtmlDecode(html));
        Assert.Matches(@"href=""/builder/chon-mon\?category=[a-z-]+#chon-mon"">Xem tất cả món</a>", WebUtility.HtmlDecode(html));
        Assert.DoesNotContain("class=\"breadcrumb", html);
        BuilderItemsTests.AssertWellFormed("sold out", html);
    });

    [Fact]
    public Task Them_puts_the_item_in_the_box_and_comes_back_to_the_same_page() => WithStockAsync(async () =>
    {
        var visitor = await SoldOutVisitorAsync(teas: 1);
        var first = await visitor.PageAsync("/checkout/soldout");
        // 280.000đ left: the dearest cakes that fit, none dearer.
        Assert.Equal(["banh-trung-thu-thap-cam", "banh-trung-thu-chay", "banh-trung-thu-hat-sen"], Offered(first));

        var added = await visitor.PostAsync("/builder/quantity?from=soldout", new() { ["slug"] = "banh-trung-thu-chay", ["quantity"] = "1" });

        Assert.Equal("/checkout/soldout", added.Headers.Location?.OriginalString);
        var again = await visitor.PageAsync("/checkout/soldout");
        Assert.Contains("Tiền hàng (2 món) 420.000đ Ngân sách 500.000đ, còn 40.000đ", Words(again));
        Assert.Empty(Offered(again));   // nothing of the group costs 40.000đ or less
        Assert.Contains("Đặt hàng với 2 món còn lại", Words(again));
        Assert.Contains("Xem tất cả món", Words(again));
    });

    [Fact]
    public Task The_notice_is_gone_once_the_visitor_opens_the_checkout_or_the_cart() => WithStockAsync(async () =>
    {
        foreach (var path in new[] { "/checkout", "/cart" })
        {
            var visitor = await SoldOutVisitorAsync(teas: 1);
            Assert.Equal(HttpStatusCode.OK, (await visitor.GetAsync("/checkout/soldout")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await visitor.GetAsync("/checkout/soldout")).StatusCode);   // a reload shows it again

            await visitor.PageAsync(path);

            Assert.Equal("/checkout", (await visitor.GetAsync("/checkout/soldout")).Headers.Location?.OriginalString);
            await fixture.WithDbAsync(db => db.Products.Where(p => p.Slug == "banh-pia").ExecuteUpdateAsync(s => s.SetProperty(p => p.Stock, 45)));
        }
    });

    [Fact]
    public Task A_box_left_empty_says_so_and_offers_no_order_button() => WithStockAsync(async () =>
    {
        var visitor = await SoldOutVisitorAsync(teas: 0);

        var page = Words(await visitor.PageAsync("/checkout/soldout"));

        Assert.Contains("Hộp của bạn không còn món nào.", page);
        Assert.DoesNotContain("Đặt hàng với", page);
        Assert.DoesNotContain("+ Thêm", page);
        Assert.Contains("Xem tất cả món", page);
    });
}
