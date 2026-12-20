using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Peekbox.Web.Data;

using static Peekbox.Tests.TestDates;

namespace Peekbox.Tests;

// "Đặt lại hộp này" on the order page (wave 5): an order's items and packaging go into the visitor's box, nothing is replaced without
// asking, and an item that is short today stops the whole thing. Orders are placed with TestOrders (Trà sen, hard box with bow).
[Collection(DatabaseCollection.Name)]
public class OrderAgainTests(PeekboxFixture fixture)
{
    private static string Order(string token) => $"/orders/{token}";

    private static string Again(string token) => $"/orders/{token}/again";

    [Fact]
    public async Task An_empty_box_is_filled_with_the_orders_items_and_packaging_and_the_builder_says_so()
    {
        var (token, _, stock) = await TestOrders.PlaceAsync(fixture, 2, PaymentMethod.CashOnDelivery);
        try
        {
            var visitor = new Visitor(fixture.Client());
            var page = await visitor.PageAsync(Order(token));
            Assert.Contains($"<form method=\"post\" action=\"{Order(token)}/again\">", Regex.Replace(page, @"\s+", " "));
            Assert.Contains(">Đặt lại hộp này</button>", page);

            var response = await visitor.PostAsync(Again(token), []);
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.Equal("/builder", response.Headers.Location?.OriginalString);   // no delivery date yet: step 1, to pick one

            var builder = await visitor.PageAsync("/builder");
            Assert.Matches(@"Đã thêm 2 món từ Đơn PEEK\d{6}\. Chọn ngày giao để tiếp tục\.", builder);
            var box = await visitor.PageAsync("/builder");   // the note is shown once; the box itself stays
            Assert.DoesNotContain("Đã thêm 2 món từ", box);
            var hamper = await fixture.WithDbAsync(db => db.Hampers.AsNoTracking().Include(h => h.Items).ThenInclude(i => i.Product).SingleAsync(h => h.Token == TokenOf(visitor)));
            Assert.Equal("hard-bow", hamper.PackagingId);
            Assert.Equal([("tra-sen", 2)], hamper.Items.Select(i => (i.Product!.Slug, i.Quantity)).ToList());
            Assert.Equal(400_000, hamper.BudgetVnd);   // 2 x 180.000 + 40.000: the budget is raised to the items and the packaging (decision 2026-12-20)
            Assert.Null(hamper.StartedFromId);
        }
        finally
        {
            await TestOrders.RestoreStockAsync(fixture, stock);
        }
    }

    [Fact]
    public async Task A_box_that_holds_items_is_asked_about_first_and_only_replace_changes_it()
    {
        var (token, _, stock) = await TestOrders.PlaceAsync(fixture, 2, PaymentMethod.CashOnDelivery);
        try
        {
            var visitor = new Visitor(fixture.Client());
            await visitor.PostAsync("/builder", new() { ["budget"] = "900000", ["deliveryDate"] = Delivery.ToString("yyyy-MM-dd") });
            await visitor.PostAsync("/builder/quantity", new() { ["slug"] = "tra-lai", ["quantity"] = "1" });

            var page = WebUtility.HtmlDecode(await visitor.PageAsync(Order(token)));
            Assert.Contains("popovertarget=\"order-again-replace\">Đặt lại hộp này</button>", page);
            Assert.Contains("Hộp của bạn đang có 1 món. Đặt lại đơn PEEK", page);
            Assert.Contains("Ngân sách và ngày giao của hộp hiện tại vẫn được giữ.", page);

            var response = await visitor.PostAsync(Again(token), []);   // without replace: back to the order page, nothing changed
            Assert.Equal(Order(token), response.Headers.Location?.OriginalString);
            Assert.Contains("tra-lai", await visitor.PageAsync("/builder/chon-mon"));
            Assert.DoesNotContain("Đã thêm 2 món", await visitor.PageAsync("/builder/chon-mon"));

            response = await visitor.PostAsync(Again(token), new() { ["replace"] = "true" });
            Assert.Equal("/builder/chon-mon#chon-mon", response.Headers.Location?.OriginalString);   // the date was kept, so the items are open
            var hamper = await fixture.WithDbAsync(db => db.Hampers.AsNoTracking().Include(h => h.Items).ThenInclude(i => i.Product).SingleAsync(h => h.Token == TokenOf(visitor)));
            Assert.Equal([("tra-sen", 2)], hamper.Items.Select(i => (i.Product!.Slug, i.Quantity)).ToList());
            Assert.Equal(Delivery, hamper.DeliveryDate);   // kept
            Assert.Equal(900_000, hamper.BudgetVnd);       // a higher budget is kept
        }
        finally
        {
            await TestOrders.RestoreStockAsync(fixture, stock);
        }
    }

    [Fact]
    public async Task An_item_that_is_short_today_turns_the_button_off_says_which_and_the_box_is_never_touched()
    {
        var (token, _, stock) = await TestOrders.PlaceAsync(fixture, 2, PaymentMethod.CashOnDelivery);
        try
        {
            await fixture.WithDbAsync(db => db.Products.Where(p => p.Slug == "tra-sen").ExecuteUpdateAsync(s => s.SetProperty(p => p.Stock, 1)));
            var visitor = new Visitor(fixture.Client());
            var page = WebUtility.HtmlDecode(await visitor.PageAsync(Order(token)));

            Assert.Contains("<button type=\"button\" class=\"btn btn--outline\" disabled aria-describedby=\"order-again-why\">Tạm chưa đặt lại được</button>", page);
            Assert.Contains("Trà sen (cần 2, còn 1). Bạn vẫn có thể tự tạo hộp với các món còn lại.", page);
            Assert.DoesNotContain("order-again-replace", page);

            var before = await fixture.WithDbAsync(db => db.Hampers.CountAsync());
            var response = await visitor.PostAsync(Again(token), new() { ["replace"] = "true" });   // forced by hand: still refused
            Assert.Equal(Order(token), response.Headers.Location?.OriginalString);
            Assert.Equal(before, await fixture.WithDbAsync(db => db.Hampers.CountAsync()));
            Assert.DoesNotContain(visitor.LastSetCookies, c => c.StartsWith(Peekbox.Web.Services.HamperCookie.Name, StringComparison.Ordinal));
        }
        finally
        {
            await TestOrders.RestoreStockAsync(fixture, stock);
        }
    }

    [Fact]
    public async Task An_unknown_token_is_a_404()
    {
        var visitor = new Visitor(fixture.Client());
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.PostAsync("/orders/nope/again", [])).StatusCode);
    }

    private static string TokenOf(Visitor visitor) => visitor.HamperToken ?? throw new InvalidOperationException("The visitor has no box.");
}
