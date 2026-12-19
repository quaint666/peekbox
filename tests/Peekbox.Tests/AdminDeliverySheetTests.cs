using System.Net;
using Peekbox.Web.Data;
using Peekbox.Web.Security.Admin;

using static Peekbox.Tests.AdminOrdersKit;

namespace Peekbox.Tests;

// The delivery sheet (wave 3): one day's orders by window, what the courier and the packer need, cancelled orders left out.
[Collection(DatabaseCollection.Name)]
public class AdminDeliverySheetTests(PeekboxFixture fixture)
{
    private async Task<Visitor> SignedInAsync(string role = AdminRoles.Staff) =>
        await AdminTestKit.SignedInAsync(fixture, await AdminTestKit.CreateUserAsync(fixture, role));

    private static string Sheet(DateOnly day) => $"/admin/delivery?date={day:yyyy-MM-dd}";

    [Fact]
    public async Task A_stop_shows_who_where_what_the_card_the_hidden_prices_and_the_money_to_collect()
    {
        var day = AdminOrdersKit.Day();
        var id = await OrderAsync(fixture, day, method: PaymentMethod.CashOnDelivery, payment: PaymentStatus.Pending, recipient: "Phạm Thị Lan", recipientPhone: "0911222333",
            cardMessage: "Chúc mừng sinh nhật!", hidePrices: true, adminNote: "Gọi trước khi giao");

        var page = await (await SignedInAsync()).PageAsync(Sheet(day));

        Assert.Contains($"PEEK{id:D6} · Phạm Thị Lan", page);
        Assert.Contains("0911 222 333", page);
        Assert.Contains("12 đường mẫu", page);
        Assert.Contains("Chúc mừng sinh nhật!", page);
        Assert.Contains("Ẩn giá:", page);
        Assert.Contains("Gọi trước khi giao", page);
        var order = await ReloadAsync(fixture, id);
        Assert.Contains($"Thu khi giao: {Peekbox.Web.Formatting.Vnd.Format(order.TotalVnd)}", page);
    }

    [Fact]
    public async Task Nothing_is_collected_for_an_order_already_paid_and_no_flags_show_when_there_are_none()
    {
        var day = AdminOrdersKit.Day();
        await OrderAsync(fixture, day, method: PaymentMethod.ZaloPay, payment: PaymentStatus.Paid);
        await OrderAsync(fixture, day, method: PaymentMethod.CashOnDelivery, payment: PaymentStatus.Paid);

        var page = await (await SignedInAsync()).PageAsync(Sheet(day));

        Assert.DoesNotContain("Thu khi giao", page);
        Assert.DoesNotContain("Ẩn giá:", page);
        Assert.DoesNotContain("Lời nhắn trên thiệp", page);
    }

    [Fact]
    public async Task Cancelled_orders_and_other_days_are_left_out_and_the_windows_come_in_order()
    {
        var day = AdminOrdersKit.Day();
        var morning = await OrderAsync(fixture, day, window: DeliveryWindow.Morning, recipient: "Sáng Một");
        var evening = await OrderAsync(fixture, day, window: DeliveryWindow.Evening, recipient: "Tối Ba");
        await OrderAsync(fixture, day, status: OrderStatus.Cancelled, recipient: "Đã Huỷ");
        await OrderAsync(fixture, AdminOrdersKit.Day(), recipient: "Ngày Khác");   // a day of its own: day + 1 can be the next test's day

        var page = await (await SignedInAsync()).PageAsync(Sheet(day));

        Assert.Contains("2 đơn", page);
        Assert.DoesNotContain("Đã Huỷ", page);
        Assert.DoesNotContain("Ngày Khác", page);
        Assert.True(page.IndexOf($"PEEK{morning:D6}", StringComparison.Ordinal) < page.IndexOf($"PEEK{evening:D6}", StringComparison.Ordinal));
        Assert.True(page.IndexOf("Sáng 8:00", StringComparison.Ordinal) < page.IndexOf("Tối", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_day_with_no_orders_says_so_and_a_bad_date_means_today()
    {
        var visitor = await SignedInAsync();

        Assert.Contains("Không có đơn giao ngày này", await visitor.PageAsync(Sheet(AdminOrdersKit.Day())));
        foreach (var bad in new[] { "", "xxx", "2031-02-30", "0000-00-00", "%00" })
        {
            Assert.Equal(HttpStatusCode.OK, (await visitor.GetAsync($"/admin/delivery?date={bad}")).StatusCode);
        }
    }

    [Fact]
    public async Task A_card_message_with_markup_is_shown_as_text()
    {
        var day = AdminOrdersKit.Day();
        await OrderAsync(fixture, day, cardMessage: "<script>alert(1)</script>");
        var visitor = await SignedInAsync();

        var raw = await (await visitor.GetAsync(Sheet(day))).Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", raw);
        Assert.DoesNotContain("<script>alert(1)</script>", raw);
    }

    [Fact]
    public async Task The_orders_screen_links_to_the_sheet_of_the_day_it_shows()
    {
        var day = AdminOrdersKit.Day();
        await OrderAsync(fixture, day);

        var page = await (await SignedInAsync()).PageAsync($"/admin/orders?date={day:yyyy-MM-dd}");

        Assert.Contains($"href=\"/admin/delivery?date={day:yyyy-MM-dd}\"", page);
    }
}
