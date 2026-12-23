using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Peekbox.Web.Data;
using Peekbox.Web.Security.Admin;
using Peekbox.Web.Services;

using static Peekbox.Tests.AdminOrdersKit;

namespace Peekbox.Tests;

// The stats (wave 4c; mockup 09). The database is shared with every other test, so each test reads the report, adds its own rows and
// reads it again: what is checked is the CHANGE its rows made. Nothing here names a visitor: the cart flag is a time on the hamper row and
// the counters are numbers per day.
[Collection(DatabaseCollection.Name)]
public class AdminStatsTests(PeekboxFixture fixture)
{
    private async Task<StatsReport> ReportAsync(int days = 30)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AdminStats>().ReportAsync(days);
    }

    private async Task<Visitor> SignedInAsync(string role = AdminRoles.Manager) =>
        await AdminTestKit.SignedInAsync(fixture, await AdminTestKit.CreateUserAsync(fixture, role));

    // An order made now (or `daysAgo` days ago) with a total the kit computes: price of 2 Trà sen + 40.000 + 25.000 - discount.
    private async Task<(int Id, long Total)> MakeAsync(int daysAgo = 0, OrderStatus status = OrderStatus.New, PaymentMethod method = PaymentMethod.ZaloPay,
        PaymentStatus payment = PaymentStatus.Paid, string phone = "0900000000", string? coupon = null, long discount = 0, DeliveryWindow window = DeliveryWindow.Morning, int quantity = 2)
    {
        var id = await OrderAsync(fixture, AdminOrdersKit.Day(), status: status, method: method, payment: payment, senderPhone: phone, couponCode: coupon, discount: discount, window: window, quantity: quantity);
        if (daysAgo > 0)
        {
            await fixture.WithDbAsync(db => db.Orders.Where(o => o.Id == id).ExecuteUpdateAsync(s => s.SetProperty(o => o.CreatedAt, TestClock.Instance.GetUtcNow().AddDays(-daysAgo))));
        }

        return (id, (await ReloadAsync(fixture, id)).TotalVnd);
    }

    // ---- the range and who may open it ----

    [Theory]
    [InlineData(null, 30)]
    [InlineData("", 30)]
    [InlineData("7", 7)]
    [InlineData("30", 30)]
    [InlineData("90", 90)]
    [InlineData("8", 30)]
    [InlineData("-7", 30)]
    [InlineData("abc", 30)]
    [InlineData("99999999999", 30)]
    public void Only_seven_thirty_and_ninety_days_are_ranges(string? text, int expected)
    {
        Assert.Equal(expected, AdminStats.RangeOf(text));
    }

    [Fact]
    public async Task Staff_cannot_open_the_stats_and_a_manager_can()
    {
        Assert.StartsWith("/admin/denied", AdminTestKit.Where(await (await SignedInAsync(AdminRoles.Staff)).GetAsync("/admin/stats")));
        Assert.Equal(HttpStatusCode.OK, (await (await SignedInAsync()).GetAsync("/admin/stats")).StatusCode);
    }

    // ---- the numbers ----

    [Fact]
    public async Task Orders_and_revenue_count_what_was_not_cancelled_and_collected_counts_what_was_paid_and_the_average_follows()
    {
        var before = await ReportAsync();
        var paid = await MakeAsync(payment: PaymentStatus.Paid);
        var pending = await MakeAsync(payment: PaymentStatus.Pending, method: PaymentMethod.CashOnDelivery);
        await MakeAsync(status: OrderStatus.Cancelled);

        var after = await ReportAsync();

        Assert.Equal(2, after.Current.Orders - before.Current.Orders);
        Assert.Equal(paid.Total + pending.Total, after.Current.RevenueVnd - before.Current.RevenueVnd);
        Assert.Equal(paid.Total, after.Current.CollectedVnd - before.Current.CollectedVnd);
        Assert.Equal(1, after.Current.Cancelled - before.Current.Cancelled);
        Assert.Equal(after.Current.RevenueVnd / after.Current.Orders, after.Current.AverageVnd);
    }

    [Fact]
    public async Task An_order_older_than_the_range_goes_to_the_period_before_and_not_to_this_one()
    {
        var before = await ReportAsync(30);
        var old = await MakeAsync(daysAgo: 40);

        var after = await ReportAsync(30);

        Assert.Equal(before.Current.Orders, after.Current.Orders);
        Assert.Equal(1, after.Previous.Orders - before.Previous.Orders);
        Assert.Equal(old.Total, after.Previous.RevenueVnd - before.Previous.RevenueVnd);
        Assert.Equal(before.Current.RevenueVnd, after.Current.RevenueVnd);
        Assert.True(after.Previous.Orders >= 1);
        var wide = await ReportAsync(90);
        Assert.True(wide.Current.Orders >= after.Current.Orders + 1);   // the 90-day range holds it
    }

    [Fact]
    public async Task The_day_bars_the_payment_mix_the_windows_the_statuses_and_the_coupons_add_up()
    {
        var before = await ReportAsync();
        await MakeAsync(method: PaymentMethod.CashOnDelivery, payment: PaymentStatus.Pending, window: DeliveryWindow.Evening, coupon: "TESTCODE", discount: 10_000, status: OrderStatus.Preparing);

        var after = await ReportAsync();

        Assert.Equal(1, after.PerDay.Last().Orders - before.PerDay.Last().Orders);   // today's bar
        Assert.Equal(30, after.PerDay.Count);
        Assert.Equal(1, after.ByPayment.Single(p => p.Method == PaymentMethod.CashOnDelivery).Orders - before.ByPayment.Single(p => p.Method == PaymentMethod.CashOnDelivery).Orders);
        Assert.Equal(1, after.ByWindow.Single(w => w.Window == DeliveryWindow.Evening).Orders - before.ByWindow.Single(w => w.Window == DeliveryWindow.Evening).Orders);
        Assert.Equal(1, after.ByStatus.Single(s => s.Status == OrderStatus.Preparing).Orders - before.ByStatus.Single(s => s.Status == OrderStatus.Preparing).Orders);
        Assert.Equal((1, 10_000L), (after.Current.CouponOrders - before.Current.CouponOrders, after.Current.DiscountVnd - before.Current.DiscountVnd));
    }

    [Fact]
    public async Task Top_items_count_boxes_and_revenue_of_the_orders_not_cancelled()
    {
        var before = (await ReportAsync()).TopItems.FirstOrDefault(t => t.Slug == "tra-sen");
        await MakeAsync(quantity: 3);
        await MakeAsync(quantity: 5, status: OrderStatus.Cancelled);

        var after = (await ReportAsync()).TopItems.Single(t => t.Slug == "tra-sen");

        Assert.Equal(3, after.Boxes - (before?.Boxes ?? 0));
        var price = await fixture.WithDbAsync(db => db.Products.Where(p => p.Slug == "tra-sen").Select(p => p.PriceVnd).SingleAsync());
        Assert.Equal(3 * price, after.RevenueVnd - (before?.RevenueVnd ?? 0));
    }

    [Fact]
    public async Task Repeat_customers_are_the_senders_of_the_period_who_have_two_or_more_orders_and_a_cancelled_one_does_not_count()
    {
        var before = (await ReportAsync()).Customers;
        var unique = (Guid.NewGuid().GetHashCode() & 0x7FFFFFFF) % 900_000 + 100_000;   // six digits of its own for each run, so earlier runs' senders do not meet
        var twice = "0911" + unique;
        var once = "0922" + unique;
        var cancelledTwice = "0933" + unique;
        await MakeAsync(phone: twice);
        await MakeAsync(phone: twice);
        await MakeAsync(phone: once);
        await MakeAsync(phone: cancelledTwice);
        await MakeAsync(phone: cancelledTwice, status: OrderStatus.Cancelled);

        var after = (await ReportAsync()).Customers;

        Assert.Equal(3, after.Customers - before.Customers);
        Assert.Equal(1, after.Repeat - before.Repeat);
    }

    [Fact]
    public async Task Reviews_and_refunds_are_counted_for_what_is_there_now()
    {
        var before = await ReportAsync();
        await MakeAsync(status: OrderStatus.Cancelled, payment: PaymentStatus.Paid);

        var after = await ReportAsync();

        Assert.Equal(1, after.RefundsToRecord - before.RefundsToRecord);
        Assert.InRange(after.RatingAverage, 0, 5);
    }

    // ---- the funnel and the counters ----

    private async Task<string> HamperAsync(DateOnly day, bool items = true, DateTimeOffset? cartViewed = null, string slug = "tra-sen")
    {
        var token = Guid.NewGuid().ToString("N");
        await fixture.WithDbAsync(async db =>
        {
            var hamper = new Hamper { Token = token, BudgetVnd = 500_000, DeliveryDate = day, PackagingId = "hard-bow", CreatedAt = TestClock.Instance.GetUtcNow(), UpdatedAt = TestClock.Instance.GetUtcNow(), CartViewedAt = cartViewed };
            if (items)
            {
                hamper.Items.Add(new HamperItem { ProductId = (await db.Products.SingleAsync(p => p.Slug == slug)).Id, Quantity = 1 });
            }

            db.Hampers.Add(hamper);
            return await db.SaveChangesAsync();
        });
        return token;
    }

    [Fact]
    public async Task The_funnel_counts_hampers_made_in_the_period_with_items_with_the_cart_opened_and_ordered()
    {
        var before = (await ReportAsync()).Funnel;
        await HamperAsync(TestDates.Delivery, items: false);
        await HamperAsync(TestDates.Delivery, items: true);
        await HamperAsync(TestDates.Delivery, items: true, cartViewed: TestClock.Instance.GetUtcNow());
        var ordered = await HamperAsync(TestDates.Delivery, items: true, cartViewed: TestClock.Instance.GetUtcNow());
        var orderId = await MakeAsync();
        await fixture.WithDbAsync(db => db.Hampers.Where(h => h.Token == ordered).ExecuteUpdateAsync(s => s.SetProperty(h => h.OrderId, orderId.Id)));

        var after = (await ReportAsync()).Funnel;

        Assert.Equal((4, 3, 2, 1), (after.Started - before.Started, after.WithItems - before.WithItems, after.CartViewed - before.CartViewed, after.Ordered - before.Ordered));
    }

    [Fact]
    public async Task Opening_the_cart_marks_the_hamper_once_and_a_hamper_with_nothing_in_it_is_not_marked()
    {
        var withItems = await HamperAsync(TestDates.Delivery);
        var empty = await HamperAsync(TestDates.Delivery, items: false);

        var visitor = new Visitor(fixture.Client(), withItems);
        await visitor.PageAsync("/cart");
        var first = await fixture.WithDbAsync(db => db.Hampers.AsNoTracking().Where(h => h.Token == withItems).Select(h => h.CartViewedAt).SingleAsync());
        await Task.Delay(20, TestContext.Current.CancellationToken);
        await visitor.PageAsync("/cart");
        var second = await fixture.WithDbAsync(db => db.Hampers.AsNoTracking().Where(h => h.Token == withItems).Select(h => h.CartViewedAt).SingleAsync());
        await new Visitor(fixture.Client(), empty).PageAsync("/cart");

        Assert.NotNull(first);
        Assert.Equal(first, second);   // the first view stays
        Assert.Null(await fixture.WithDbAsync(db => db.Hampers.AsNoTracking().Where(h => h.Token == empty).Select(h => h.CartViewedAt).SingleAsync()));
    }

    private Task<long> CountedAsync(string slug) => fixture.WithDbAsync(async db =>
        (await db.DailyCounters.AsNoTracking().Where(c => c.Name == StatsCounters.ExpiryBlockPrefix + slug).ToListAsync()).Sum(c => c.Count));

    [Fact]
    public async Task A_cart_that_shows_the_expired_warning_counts_once_per_item_per_view_and_the_stats_show_it()
    {
        // Bánh pía mini expires 30/04/2027, so for a delivery day after that it is out of date.
        var late = new DateOnly(2027, 5, 20);
        if (late <= TestDates.TodayInVietnam.AddDays(1))
        {
            return;   // the seed's date has passed: nothing to show
        }

        var before = await CountedAsync("banh-pia");
        var reportBefore = await ReportAsync();
        var token = await HamperAsync(late, slug: "banh-pia");
        var visitor = new Visitor(fixture.Client(), token);

        await visitor.PageAsync("/cart");
        await visitor.PageAsync("/cart");

        Assert.Equal(2, await CountedAsync("banh-pia") - before);
        Assert.Equal(2, (await ReportAsync()).BlockedTotal - reportBefore.BlockedTotal);
    }

    [Fact]
    public async Task Twenty_counts_at_the_same_moment_are_all_counted()
    {
        var name = "expiry_block:zz-parallel-" + Guid.NewGuid().ToString("N")[..8];

        await Task.WhenAll(Enumerable.Range(0, 20).Select(async _ =>
        {
            using var scope = fixture.Factory.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<StatsCounters>().AddAsync(name);
        }));

        Assert.Equal(20, await fixture.WithDbAsync(db => db.DailyCounters.Where(c => c.Name == name).SumAsync(c => c.Count)));
        await fixture.WithDbAsync(db => db.DailyCounters.Where(c => c.Name == name).ExecuteDeleteAsync());
    }

    [Fact]
    public async Task A_counter_holds_only_a_day_a_name_and_a_number_never_an_address_or_a_cookie()
    {
        var columns = await fixture.WithDbAsync(db => db.Database.SqlQuery<string>($"SELECT column_name AS \"Value\" FROM information_schema.columns WHERE table_name = 'DailyCounters' ORDER BY column_name").ToListAsync());

        Assert.Equal(["Count", "Day", "Name"], columns);
    }

    // ---- the page ----

    [Fact]
    public async Task The_page_shows_the_cards_the_bars_the_funnel_and_the_range_menu()
    {
        await MakeAsync();
        var manager = await SignedInAsync();

        var page = await manager.PageAsync("/admin/stats");

        foreach (var text in new[] { "Đơn hàng", "Doanh thu", "Giá trị đơn trung bình", "Món bị chặn vì hết hạn", "Đơn hàng theo ngày", "Từ hộp quà đến đơn hàng", "Món được chọn nhiều nhất", "30 ngày gần nhất" })
        {
            Assert.Contains(text, page);
        }

        Assert.Equal(30, Regex.Matches(page, "class=\"admin-stats__bar\"").Count);
        Assert.Equal(7, Regex.Matches(await manager.PageAsync("/admin/stats?range=7"), "class=\"admin-stats__bar\"").Count);
        Assert.Equal(90, Regex.Matches(await manager.PageAsync("/admin/stats?range=90"), "class=\"admin-stats__bar\"").Count);
        Assert.Equal(30, Regex.Matches(await manager.PageAsync("/admin/stats?range=nonsense"), "class=\"admin-stats__bar\"").Count);
    }

    [Fact]
    public async Task The_page_uses_no_inline_style_because_the_csp_forbids_it()
    {
        await MakeAsync();
        var raw = await (await (await SignedInAsync()).GetAsync("/admin/stats")).Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.DoesNotContain("style=\"", raw);
    }

    [Fact]
    public async Task A_change_text_says_up_down_or_that_there_is_nothing_to_compare()
    {
        var report = await ReportAsync(7);
        var model = new Peekbox.Web.Models.Admin.AdminStatsViewModel(report);

        Assert.StartsWith("↑ 50%", model.ChangeText(3, 2));
        Assert.StartsWith("↓ 50%", model.ChangeText(1, 2));
        Assert.StartsWith("↑ 0%", model.ChangeText(2, 2));
        Assert.Equal("7 ngày trước chưa có số liệu", model.ChangeText(5, 0));
    }
}
