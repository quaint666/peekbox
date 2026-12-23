using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Peekbox.Web.Data;
using Peekbox.Web.Security.Admin;
using Peekbox.Web.Services;

using static Peekbox.Tests.AdminOrdersKit;

namespace Peekbox.Tests;

// The delivery limits (wave 4a): the general rule (days ahead and the time of day) changes the first delivery day; a special day can be
// closed, limited to a number of orders in the whole day, or open with a note; the checkout and the order itself obey it, and two orders
// racing for the last place of a limited day cannot both win. Every test that saves a rule puts the default back.
[Collection(DatabaseCollection.Name)]
public class AdminCutoffsTests(PeekboxFixture fixture)
{
    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private SettingsStore Store => fixture.Factory.Services.GetRequiredService<SettingsStore>();

    private async Task<Visitor> SignedInAsync(string role = AdminRoles.Manager) =>
        await AdminTestKit.SignedInAsync(fixture, await AdminTestKit.CreateUserAsync(fixture, role));

    private async Task RestoringAsync(Func<Task> test)
    {
        var before = Store.Current;
        try
        {
            await test();
        }
        finally
        {
            await fixture.WithDbAsync(async db =>
            {
                await db.DeliveryRules.ExecuteDeleteAsync();
                return await db.DeliveryDays.Where(d => d.Date >= TestDates.TodayInVietnam).ExecuteDeleteAsync();
            });
            Store.Replace(before);
        }
    }

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd");

    private static Dictionary<string, string> Day(DateOnly day, string kind = "closed", string limit = "", string note = "") => new()
    {
        ["date"] = Iso(day), ["kind"] = kind, ["limit"] = limit, ["note"] = note,
    };

    // ---- the first delivery day ----

    private BuilderLimits LimitsAt(string utc, int minDays, TimeOnly? cutoff)
    {
        var store = new SettingsStore(fixture.Factory.Services.GetRequiredService<IConfiguration>());
        store.Replace(new DeliveryRule { MinDaysAhead = minDays, CutoffTime = cutoff });
        return new BuilderLimits(new FixedClock(DateTimeOffset.Parse(utc)), store);
    }

    [Theory]
    [InlineData("2027-03-10T03:00:00Z", 1, null, "2027-03-11")]     // 10:00 in Vietnam, no time of day: tomorrow as before
    [InlineData("2027-03-10T03:00:00Z", 2, null, "2027-03-12")]     // two days ahead
    [InlineData("2027-03-10T09:59:00Z", 1, "17:00", "2027-03-11")]  // 16:59: before the time of day
    [InlineData("2027-03-10T10:00:00Z", 1, "17:00", "2027-03-12")]  // 17:00 exactly: one day later
    [InlineData("2027-03-10T10:01:00Z", 2, "17:00", "2027-03-13")]  // after it, with two days ahead
    [InlineData("2027-03-10T17:30:00Z", 1, "17:00", "2027-03-11")]  // 00:30 the next day in Vietnam: a new day, before the time of day
    [InlineData("2027-03-10T03:00:00Z", 14, null, "2027-03-24")]
    public void The_first_delivery_day_follows_the_rule_in_Vietnam_time(string utc, int minDays, string? cutoff, string expected)
    {
        var limits = LimitsAt(utc, minDays, cutoff is null ? null : TimeOnly.Parse(cutoff));

        // 17:30Z on the 10th is 00:30 on the 11th in Vietnam, so "today" is the 11th there
        var wasNextDay = utc.StartsWith("2027-03-10T17", StringComparison.Ordinal);
        Assert.Equal(DateOnly.Parse(expected).AddDays(wasNextDay ? 1 : 0), limits.Earliest);
    }

    [Fact]
    public void With_no_saved_rule_the_first_delivery_day_is_tomorrow_whatever_the_hour()
    {
        var limits = new BuilderLimits(new FixedClock(DateTimeOffset.Parse("2027-03-10T16:00:00Z")));

        Assert.Equal(limits.Today.AddDays(1), limits.Earliest);
    }

    // ---- who may open it ----

    [Fact]
    public async Task Staff_cannot_open_or_post_the_limits_but_a_manager_can_open_them()
    {
        await RestoringAsync(async () =>
        {
            var staff = await SignedInAsync(AdminRoles.Staff);
            Assert.StartsWith("/admin/denied", AdminTestKit.Where(await staff.GetAsync("/admin/cutoffs")));
            await staff.PageAsync("/admin/account");
            Assert.StartsWith("/admin/denied", AdminTestKit.Where(await staff.PostAsync("/admin/cutoffs/rule", new() { ["minDaysAhead"] = "5", ["cutoff"] = "" })));
            Assert.StartsWith("/admin/denied", AdminTestKit.Where(await staff.PostAsync("/admin/cutoffs/day", Day(TestDates.Delivery))));
            Assert.Equal(DeliveryRuleInfo.Default, Store.Current.Rule);

            Assert.Equal(HttpStatusCode.OK, (await (await SignedInAsync()).GetAsync("/admin/cutoffs")).StatusCode);
        });
    }

    // ---- the general rule ----

    [Fact]
    public async Task Saving_the_rule_changes_what_the_site_runs_on_at_once_and_is_logged()
    {
        await RestoringAsync(async () =>
        {
            var name = await AdminTestKit.CreateUserAsync(fixture, AdminRoles.Manager);
            var visitor = await AdminTestKit.SignedInAsync(fixture, name);
            await visitor.PageAsync("/admin/cutoffs");

            var response = await visitor.PostAsync("/admin/cutoffs/rule", new() { ["minDaysAhead"] = "3", ["cutoff"] = "17:30" });

            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.Equal(new DeliveryRuleInfo(3, new TimeOnly(17, 30)), Store.Current.Rule);
            Assert.Contains("Đã lưu quy tắc chung.", await visitor.PageAsync(response.Headers.Location!.OriginalString));
            var line = await fixture.WithDbAsync(db => db.AdminAudit.AsNoTracking().SingleAsync(e => e.UserName == name));
            Assert.Equal((AuditActions.RulesSave, "đặt trước 1 → 3 ngày; giờ chốt không có → 17:30"), (line.Action, line.Summary));
        });
    }

    [Theory]
    [InlineData("0", "")]
    [InlineData("15", "")]
    [InlineData("x", "")]
    [InlineData("", "")]
    [InlineData("2", "25:00")]
    [InlineData("2", "5pm")]
    public async Task A_bad_rule_gives_a_page_with_the_problem_and_changes_nothing(string days, string cutoff)
    {
        await RestoringAsync(async () =>
        {
            var visitor = await SignedInAsync();
            await visitor.PageAsync("/admin/cutoffs");

            var response = await visitor.PostAsync("/admin/cutoffs/rule", new() { ["minDaysAhead"] = days, ["cutoff"] = cutoff });

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains("Chưa lưu được:", await visitor.TextAsync(response));
            Assert.Equal(DeliveryRuleInfo.Default, Store.Current.Rule);
            Assert.False(await fixture.WithDbAsync(db => db.DeliveryRules.AnyAsync()));
        });
    }

    [Fact]
    public async Task After_a_restart_the_saved_rule_is_loaded_again()
    {
        await RestoringAsync(async () =>
        {
            await (await SignedInAsync()).PageAsync("/admin/cutoffs");
            await fixture.WithDbAsync(db => db.DeliveryRules.ExecuteDeleteAsync());
            var visitor = await SignedInAsync();
            await visitor.PageAsync("/admin/cutoffs");
            await visitor.PostAsync("/admin/cutoffs/rule", new() { ["minDaysAhead"] = "4", ["cutoff"] = "15:00" });

            var fresh = new SettingsStore(fixture.Factory.Services.GetRequiredService<IConfiguration>());
            await new SettingsLoader(fixture.Factory.Services.GetRequiredService<IServiceScopeFactory>(), fresh,
                fixture.Factory.Services.GetRequiredService<Microsoft.Extensions.Logging.ILogger<SettingsLoader>>()).StartAsync(CancellationToken.None);

            Assert.Equal(new DeliveryRuleInfo(4, new TimeOnly(15, 0)), fresh.Current.Rule);
        });
    }

    // ---- special days ----

    [Fact]
    public async Task A_day_is_made_edited_and_removed_and_each_change_is_logged()
    {
        await RestoringAsync(async () =>
        {
            var name = await AdminTestKit.CreateUserAsync(fixture, AdminRoles.Manager);
            var visitor = await AdminTestKit.SignedInAsync(fixture, name);
            var day = AdminOrdersKit.Day();
            await visitor.PageAsync("/admin/cutoffs?create=true");

            await visitor.PostAsync("/admin/cutoffs/day", Day(day, "closed", note: "Nghỉ Tết"));
            await visitor.PostAsync("/admin/cutoffs/day", Day(day, "limited", "20", "Cao điểm"));
            Assert.Equal(1, await fixture.WithDbAsync(db => db.DeliveryDays.CountAsync(d => d.Date == day)));
            var row = await fixture.WithDbAsync(db => db.DeliveryDays.AsNoTracking().SingleAsync(d => d.Date == day));
            Assert.Equal((DeliveryDayKind.Limited, 20, "Cao điểm"), (row.Kind, row.Limit, row.Note));
            Assert.Contains("Cao điểm", await visitor.PageAsync("/admin/cutoffs"));

            await visitor.PostAsync("/admin/cutoffs/day/delete", new() { ["date"] = Iso(day) });
            Assert.False(await fixture.WithDbAsync(db => db.DeliveryDays.AnyAsync(d => d.Date == day)));

            var actions = await fixture.WithDbAsync(db => db.AdminAudit.AsNoTracking().Where(e => e.UserName == name).OrderBy(e => e.Id).Select(e => e.Action).ToListAsync());
            Assert.Equal([AuditActions.DaySave, AuditActions.DaySave, AuditActions.DayDelete], actions);
        });
    }

    [Fact]
    public async Task Closing_a_day_that_already_has_orders_says_how_many_and_keeps_them()
    {
        await RestoringAsync(async () =>
        {
            var day = AdminOrdersKit.Day();
            var id = await OrderAsync(fixture, day);
            await OrderAsync(fixture, day, status: OrderStatus.Cancelled);
            var visitor = await SignedInAsync();
            await visitor.PageAsync("/admin/cutoffs?create=true");

            var response = await visitor.PostAsync("/admin/cutoffs/day", Day(day));

            Assert.Contains("Ngày này đã có 1 đơn", await visitor.PageAsync(response.Headers.Location!.OriginalString));
            Assert.Equal(OrderStatus.New, (await ReloadAsync(fixture, id)).Status);
        });
    }

    [Theory]
    [InlineData("past")]
    [InlineData("far")]
    [InlineData("nodate")]
    [InlineData("badkind")]
    [InlineData("nolimit")]
    [InlineData("hugelimit")]
    [InlineData("longnote")]
    public async Task A_bad_day_gives_a_page_with_the_problem_and_saves_nothing(string what)
    {
        await RestoringAsync(async () =>
        {
            var visitor = await SignedInAsync();
            await visitor.PageAsync("/admin/cutoffs?create=true");
            var form = what switch
            {
                "past" => Day(TestDates.TodayInVietnam.AddDays(-1)),
                "far" => Day(TestDates.TodayInVietnam.AddYears(2)),
                "nodate" => new Dictionary<string, string> { ["date"] = "", ["kind"] = "closed", ["limit"] = "", ["note"] = "" },
                "badkind" => Day(TestDates.Delivery, "maybe"),
                "nolimit" => Day(TestDates.Delivery, "limited", ""),
                "hugelimit" => Day(TestDates.Delivery, "limited", "100000"),
                _ => Day(TestDates.Delivery, "closed", note: new string('x', 201)),
            };

            var response = await visitor.PostAsync("/admin/cutoffs/day", form);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains("Chưa lưu được:", await visitor.TextAsync(response));
            Assert.False(await fixture.WithDbAsync(db => db.DeliveryDays.AnyAsync(d => d.Date >= TestDates.TodayInVietnam)));
        });
    }

    [Fact]
    public async Task A_note_with_markup_is_shown_as_text_and_deleting_a_missing_day_is_a_notice()
    {
        await RestoringAsync(async () =>
        {
            var visitor = await SignedInAsync();
            await visitor.PageAsync("/admin/cutoffs?create=true");
            await visitor.PostAsync("/admin/cutoffs/day", Day(AdminOrdersKit.Day(), "open", note: "<script>alert(1)</script>"));

            var raw = await (await visitor.GetAsync("/admin/cutoffs")).Content.ReadAsStringAsync();
            Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", raw);
            Assert.DoesNotContain("<script>alert(1)</script>", raw);

            var gone = await visitor.PostAsync("/admin/cutoffs/day/delete", new() { ["date"] = "2031-01-01" });
            Assert.Contains("Không tìm thấy ngày đặc biệt", await visitor.PageAsync(gone.Headers.Location!.OriginalString));
        });
    }

    // ---- what the shop does with a day's rule ----

    private async Task SetDayAsync(DateOnly day, DeliveryDayKind kind, int? limit = null) =>
        await fixture.WithDbAsync(async db =>
        {
            db.DeliveryDays.Add(new DeliveryDay { Date = day, Kind = kind, Limit = limit, UpdatedAt = TestClock.Instance.GetUtcNow() });
            return await db.SaveChangesAsync();
        });

    [Fact]
    public async Task A_closed_day_has_every_window_full_and_the_nearest_open_day_is_offered()
    {
        await RestoringAsync(async () =>
        {
            var day = TestDates.Delivery.AddDays(3);
            await SetDayAsync(day, DeliveryDayKind.Closed);
            await SetDayAsync(day.AddDays(1), DeliveryDayKind.Closed);

            using var scope = fixture.Factory.Services.CreateScope();
            var slots = await scope.ServiceProvider.GetRequiredService<DeliveryCapacity>().SlotsAsync(day);

            Assert.True(slots.DayFull);
            Assert.Equal(day.AddDays(-1), slots.NearestFreeDay);   // the day after is closed too; the later one first when as near, so the day before wins here
        });
    }

    [Fact]
    public async Task A_limited_day_is_full_once_it_has_taken_its_number_and_an_open_day_is_never_full()
    {
        await RestoringAsync(async () =>
        {
            var limited = AdminOrdersKit.Day();
            await SetDayAsync(limited, DeliveryDayKind.Limited, 2);
            await OrderAsync(fixture, limited, window: DeliveryWindow.Morning);
            using var scope = fixture.Factory.Services.CreateScope();
            var capacity = scope.ServiceProvider.GetRequiredService<DeliveryCapacity>();
            Assert.False((await capacity.SlotsAsync(limited)).DayFull);

            await OrderAsync(fixture, limited, window: DeliveryWindow.Evening);
            await OrderAsync(fixture, limited, window: DeliveryWindow.Afternoon, status: OrderStatus.Cancelled);   // a cancelled order does not count

            Assert.True((await capacity.SlotsAsync(limited)).DayFull);

            var open = AdminOrdersKit.Day();
            await SetDayAsync(open, DeliveryDayKind.Open);
            Assert.False((await capacity.SlotsAsync(open)).DayFull);
        });
    }

    private async Task<PlaceOutcome> TryPlaceAsync(DateOnly day, DeliveryWindow window)
    {
        var token = Guid.NewGuid().ToString("N");
        var ward = await fixture.WithDbAsync(db => db.Wards.AsNoTracking().OrderBy(w => w.SortOrder).FirstAsync(w => w.Ring == 1));
        await fixture.WithDbAsync(async db =>
        {
            var hamper = new Hamper { Token = token, BudgetVnd = 500_000, DeliveryDate = day, PackagingId = "hard-bow", CreatedAt = TestClock.Instance.GetUtcNow(), UpdatedAt = TestClock.Instance.GetUtcNow() };
            hamper.Items.Add(new HamperItem { ProductId = (await db.Products.SingleAsync(p => p.Slug == "tra-sen")).Id, Quantity = 1 });
            db.Hampers.Add(hamper);
            return await db.SaveChangesAsync();
        });
        using var scope = fixture.Factory.Services.CreateScope();
        var result = await scope.ServiceProvider.GetRequiredService<OrderService>().PlaceAsync(token, new OrderRequest(
            "Nguyễn Văn A", "0900000000", "ten@example.com", "Trần Thị B", "0900111111", ward.Id, "12 đường mẫu", window, PaymentMethod.CashOnDelivery));
        return result.Outcome;
    }

    [Fact]
    public async Task An_order_for_a_closed_day_is_refused_and_takes_no_stock()
    {
        await RestoringAsync(async () =>
        {
            var day = TestDates.Delivery.AddDays(5);
            await SetDayAsync(day, DeliveryDayKind.Closed);
            var before = await StockAsync(fixture);

            var outcome = await TryPlaceAsync(day, DeliveryWindow.Morning);

            Assert.Equal(PlaceOutcome.WindowFull, outcome);
            Assert.Equal(before["tra-sen"], (await StockAsync(fixture))["tra-sen"]);
            Assert.Equal(0, await fixture.WithDbAsync(db => db.Orders.CountAsync(o => o.DeliveryDate == day)));
        });
    }

    [Fact]
    public async Task Eight_orders_at_the_same_moment_for_a_day_limited_to_three_let_exactly_three_in()
    {
        await RestoringAsync(async () =>
        {
            var day = TestDates.Delivery.AddDays(7);
            await SetDayAsync(day, DeliveryDayKind.Limited, 3);
            var windows = new[] { DeliveryWindow.Morning, DeliveryWindow.Afternoon, DeliveryWindow.Evening };

            var outcomes = await Task.WhenAll(Enumerable.Range(0, 8).Select(n => Task.Run(() => TryPlaceAsync(day, windows[n % 3]))));

            Assert.Equal(3, outcomes.Count(o => o == PlaceOutcome.Placed));
            Assert.Equal(5, outcomes.Count(o => o == PlaceOutcome.WindowFull));
            Assert.Equal(3, await fixture.WithDbAsync(db => db.Orders.CountAsync(o => o.DeliveryDate == day)));
        });
    }
}
