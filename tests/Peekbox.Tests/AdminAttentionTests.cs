using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Peekbox.Web.Data;
using Peekbox.Web.Security.Admin;

using static Peekbox.Tests.AdminOrdersKit;

namespace Peekbox.Tests;

// The "needs attention" strip on the orders screen (wave 3): new orders, ZaloPay orders not paid, cancelled orders that were paid
// (a refund to record), items sold out, low or past their date. The numbers count every day and every test's rows, so each test
// compares the number before and after it adds its own row.
[Collection(DatabaseCollection.Name)]
public class AdminAttentionTests(PeekboxFixture fixture) : IAsyncLifetime
{
    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    // The items a test made for itself go with the test: the catalogue tests count every item in the shared database.
    public async ValueTask DisposeAsync() => await AdminTestKit.DeleteTestProductsAsync(fixture);

    private async Task<Visitor> SignedInAsync(string role = AdminRoles.Staff) =>
        await AdminTestKit.SignedInAsync(fixture, await AdminTestKit.CreateUserAsync(fixture, role));

    // The number on the chip that ends with this label, or 0 when the chip is not shown.
    private static int Chip(string page, string label)
    {
        var match = Regex.Match(page, @"<strong>(\d+)</strong> " + Regex.Escape(label));
        return match.Success ? int.Parse(match.Groups[1].Value) : 0;
    }

    private async Task<string> OrdersPageAsync(Visitor visitor) => await visitor.PageAsync($"/admin/orders?date={TestDates.TodayInVietnam.AddYears(5):yyyy-MM-dd}");

    [Fact]
    public async Task A_new_order_adds_one_to_the_new_orders_chip_and_the_chip_links_to_the_list()
    {
        var visitor = await SignedInAsync();
        var before = Chip(await OrdersPageAsync(visitor), "đơn mới");

        await OrderAsync(fixture, AdminOrdersKit.Day(), status: OrderStatus.New);

        var page = await OrdersPageAsync(visitor);
        Assert.Equal(before + 1, Chip(page, "đơn mới"));
        Assert.Contains("href=\"/admin/orders?date=&status=new\"", page);
    }

    [Fact]
    public async Task A_zalopay_order_not_paid_counts_as_unpaid_and_the_filter_lists_it_without_the_paid_ones()
    {
        var visitor = await SignedInAsync();
        var before = Chip(await OrdersPageAsync(visitor), "đơn chờ thanh toán ZaloPay");
        var day = AdminOrdersKit.Day();
        await OrderAsync(fixture, day, payment: PaymentStatus.Pending, recipient: "Chờ Trả Một");
        await OrderAsync(fixture, day, payment: PaymentStatus.Failed, recipient: "Lỗi Trả Hai");
        await OrderAsync(fixture, day, payment: PaymentStatus.Paid, recipient: "Đã Trả Ba");
        await OrderAsync(fixture, day, payment: PaymentStatus.Pending, status: OrderStatus.Cancelled, recipient: "Huỷ Chưa Trả Bốn");
        await OrderAsync(fixture, day, method: PaymentMethod.CashOnDelivery, payment: PaymentStatus.Pending, recipient: "Tiền Mặt Năm");

        Assert.Equal(before + 2, Chip(await OrdersPageAsync(visitor), "đơn chờ thanh toán ZaloPay"));
        var list = await visitor.PageAsync($"/admin/orders?date={day:yyyy-MM-dd}&pay=unpaid");
        Assert.Contains("Chờ Trả Một", list);
        Assert.Contains("Lỗi Trả Hai", list);
        Assert.DoesNotContain("Đã Trả Ba", list);
        Assert.DoesNotContain("Huỷ Chưa Trả Bốn", list);
        Assert.DoesNotContain("Tiền Mặt Năm", list);
    }

    [Fact]
    public async Task A_cancelled_paid_zalopay_order_counts_as_a_refund_to_record_until_it_is_recorded()
    {
        var visitor = await SignedInAsync(AdminRoles.Manager);
        var before = Chip(await OrdersPageAsync(visitor), "đơn huỷ cần hoàn tiền");
        var day = AdminOrdersKit.Day();
        var owed = await OrderAsync(fixture, day, status: OrderStatus.Cancelled, payment: PaymentStatus.Paid, recipient: "Cần Hoàn Một");
        await OrderAsync(fixture, day, status: OrderStatus.Cancelled, payment: PaymentStatus.Refunded, recipient: "Đã Hoàn Hai");

        Assert.Equal(before + 1, Chip(await OrdersPageAsync(visitor), "đơn huỷ cần hoàn tiền"));
        var list = await visitor.PageAsync($"/admin/orders?date={day:yyyy-MM-dd}&pay=refund");
        Assert.Contains("Cần Hoàn Một", list);
        Assert.DoesNotContain("Đã Hoàn Hai", list);

        await fixture.WithDbAsync(db => db.Orders.Where(o => o.Id == owed).ExecuteUpdateAsync(s => s.SetProperty(o => o.PaymentStatus, PaymentStatus.Refunded)));
        Assert.Equal(before, Chip(await OrdersPageAsync(visitor), "đơn huỷ cần hoàn tiền"));
    }

    [Fact]
    public async Task Items_sold_out_low_or_past_their_date_show_as_chips_that_link_to_the_items_list()
    {
        var visitor = await SignedInAsync();
        var page0 = await OrdersPageAsync(visitor);
        var (out0, low0, past0) = (Chip(page0, "món hết hàng"), Chip(page0, "món sắp hết"), Chip(page0, "món quá hạn dùng"));
        await fixture.WithDbAsync(async db =>
        {
            var category = await db.Categories.AsNoTracking().OrderBy(c => c.SortOrder).FirstAsync();
            Product Make(int stock, DateOnly? expiry) => new()
            {
                Slug = "zz-test-" + Guid.NewGuid().ToString("N")[..12], CategoryId = category.Id, Name = "Món chú ý", Brand = "H", Origin = "VN",
                WeightGrams = 10, ExpiryDate = expiry, PriceVnd = 1000, Stock = stock, Description = "x", ImagePath = "/images/x.webp",
            };
            db.Products.AddRange(Make(0, null), Make(2, null), Make(50, TestDates.TodayInVietnam.AddDays(-3)));
            await db.SaveChangesAsync();
            return 0;
        });

        var page = await OrdersPageAsync(visitor);

        Assert.Equal(out0 + 1, Chip(page, "món hết hàng"));
        Assert.Equal(low0 + 1, Chip(page, "món sắp hết"));
        Assert.Equal(past0 + 1, Chip(page, "món quá hạn dùng"));
        Assert.Contains("href=\"/admin/items?status=out\"", page);
        Assert.Contains("href=\"/admin/items?status=low\"", page);
        Assert.Contains("href=\"/admin/items?status=expired\"", page);
    }

    [Fact]
    public async Task An_unknown_pay_filter_is_ignored_and_the_filter_survives_a_change_of_day()
    {
        var visitor = await SignedInAsync();
        var day = AdminOrdersKit.Day();
        await OrderAsync(fixture, day, recipient: "Một Đơn Bất Kỳ");

        Assert.Contains("Một Đơn Bất Kỳ", await visitor.PageAsync($"/admin/orders?date={day:yyyy-MM-dd}&pay=%00bogus"));
        Assert.Contains("pay=unpaid", await visitor.PageAsync($"/admin/orders?date={day:yyyy-MM-dd}&pay=unpaid"));   // the day chips keep it
    }
}
