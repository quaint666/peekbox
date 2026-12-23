using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Peekbox.Web.Data;
using Peekbox.Web.Formatting;
using Peekbox.Web.Services;

namespace Peekbox.Tests;

// The day chips of step 1 (2026-12-19 redesign): the seven days from the earliest one (the mockup), each a button
// that fills the date box (builder-budget.ts) and saves nothing; a day that is closed or full in every window is off
// and says "Kín". "Ngày khác" opens the calendar.
[Collection(DatabaseCollection.Name)]
public class BuilderDaysTests(PeekboxFixture fixture)
{
    private static string Html(string html) => WebUtility.HtmlDecode(html);

    private DateOnly Earliest() { using var scope = fixture.Factory.Services.CreateScope(); return scope.ServiceProvider.GetRequiredService<BuilderLimits>().Earliest; }

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    // The chips of #days, "Ngày khác" left out: the label, whether it can be pressed, its day and whether it is marked.
    private static List<(string Label, bool Free, string Value, string Pressed)> Chips(string html)
    {
        var days = Regex.Match(html, @"<div class=""chips"" id=""days""[^>]*>([\s\S]*?)</div>").Groups[1].Value;
        return Regex.Matches(days, @"<button type=""button""(?: data-day=""([\d-]+)"" aria-pressed=""(true|false)"")?( disabled)?>([^<]+)</button>")
            .Select(m => (m.Groups[4].Value, m.Groups[3].Value == "", m.Groups[1].Value, m.Groups[2].Value)).ToList();
    }

    [Fact]
    public async Task Seven_chips_from_the_earliest_day_with_the_weekday_and_the_day_and_month_then_Ngay_khac()
    {
        var first = Earliest();
        var html = Html(await new Visitor(fixture.Client()).PageAsync("/builder"));

        var chips = Chips(html);
        Assert.Equal(7, chips.Count);
        // Written out on purpose (Sunday first, as DayOfWeek counts).
        string[] names = ["Chủ Nhật", "Thứ Hai", "Thứ Ba", "Thứ Tư", "Thứ Năm", "Thứ Sáu", "Thứ Bảy"];
        var thisYear = TestDates.TodayInVietnam.Year;
        for (var i = 0; i < 7; i++)
        {
            var day = first.AddDays(i);
            var date = day.Year == thisYear ? day.ToString("dd/MM", CultureInfo.InvariantCulture) : VnDate.Day(day);
            Assert.Equal($"{names[(int)day.DayOfWeek]} {date}", chips[i].Label.Replace(" · Kín", ""));
        }

        Assert.Equal(Iso(first), chips[0].Value);
        Assert.All(chips, c => Assert.NotEqual("true", c.Pressed));   // nothing is picked for the visitor
        Assert.Contains("<button type=\"button\" data-day=\"other\" aria-pressed=\"false\">Ngày khác</button>", html);
        Assert.Contains("<div class=\"chips\" id=\"days\" role=\"group\" aria-label=\"Ngày giao gần nhất\">", html);
        Assert.Contains("<p class=\"start__note\">“Kín” là ngày đã đủ đơn hoặc cửa hàng không nhận giao.</p>", html);
    }

    [Fact]
    public async Task A_closed_day_is_off_and_says_Kin_and_the_others_can_be_pressed()
    {
        var closed = Earliest().AddDays(2);
        await fixture.WithDbAsync(db => db.DeliveryDays.AddAsync(new DeliveryDay { Date = closed, Kind = DeliveryDayKind.Closed, UpdatedAt = TestClock.Instance.GetUtcNow() }).AsTask().ContinueWith(_ => db.SaveChangesAsync()).Unwrap());
        try
        {
            var html = Html(await new Visitor(fixture.Client()).PageAsync("/builder"));
            var chips = Chips(html);

            Assert.False(chips[2].Free);
            Assert.EndsWith(" · Kín", chips[2].Label);
            Assert.Equal([true, true, false, true, true, true, true], chips.Select(c => c.Free));
            Assert.DoesNotContain($"data-day=\"{Iso(closed)}\"", html);   // no way to pick it from the chips
        }
        finally
        {
            await fixture.WithDbAsync(db => db.DeliveryDays.Where(d => d.Date == closed).ExecuteDeleteAsync());
        }
    }

    [Fact]
    public async Task A_day_full_in_every_window_is_off_but_a_day_with_one_window_left_is_not()
    {
        var full = Earliest().AddDays(3);
        var partly = Earliest().AddDays(4);
        var ids = new List<int>();
        foreach (var window in DeliveryWindows.All)
        {
            ids.Add(await AdminOrdersKit.OrderAsync(fixture, full, window: window));
        }

        ids.Add(await AdminOrdersKit.OrderAsync(fixture, partly, window: DeliveryWindow.Morning));
        ids.Add(await AdminOrdersKit.OrderAsync(fixture, partly, window: DeliveryWindow.Afternoon));
        try
        {
            await using var strict = fixture.Factory.WithWebHostBuilder(builder => builder.UseSetting("Delivery:OrdersPerWindow", "1"));
            var chips = Chips(Html(await new Visitor(strict.CreateClient()).PageAsync("/builder")));

            Assert.False(chips[3].Free);   // morning, afternoon and evening each took their one
            Assert.True(chips[4].Free);    // the evening is still free
        }
        finally
        {
            await fixture.WithDbAsync(db => db.Orders.Where(o => ids.Contains(o.Id)).ExecuteDeleteAsync());
        }
    }

    // A saved day that is one of the chips marks that chip, and only it; a saved day further away marks "Ngày khác".
    [Fact]
    public async Task A_saved_day_marks_its_chip_and_a_later_one_marks_Ngay_khac()
    {
        var day = Earliest().AddDays(1);
        var visitor = new Visitor(fixture.Client());
        Assert.Equal(HttpStatusCode.Redirect, (await visitor.PostAsync("/builder", new() { ["budget"] = "500000", ["deliveryDate"] = Iso(day) })).StatusCode);

        var html = Html(await visitor.PageAsync("/builder"));
        Assert.Contains($"aria-describedby=\"date-error\" value=\"{VnDate.Day(day)}\"", html);
        Assert.Equal([Iso(day)], Chips(html).Where(c => c.Pressed == "true").Select(c => c.Value));
        Assert.Contains("data-day=\"other\" aria-pressed=\"false\"", html);

        var later = Earliest().AddDays(20);
        await visitor.PostAsync("/builder", new() { ["budget"] = "500000", ["deliveryDate"] = Iso(later) });
        html = Html(await visitor.PageAsync("/builder"));
        Assert.DoesNotContain(Chips(html), c => c.Pressed == "true");
        Assert.Contains("data-day=\"other\" aria-pressed=\"true\"", html);
    }

    // The old chips sent pickDate; it is no field of the form any more, so only the date box counts.
    [Theory]
    [InlineData("2020-01-01")]
    [InlineData("not-a-day")]
    public async Task An_old_pickDate_field_is_ignored_and_an_empty_date_box_is_refused(string pick)
    {
        var visitor = new Visitor(fixture.Client());

        var response = await visitor.PostAsync("/builder", new() { ["budget"] = "500000", ["deliveryDate"] = "", ["pickDate"] = pick });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);   // the page again, with the message
        Assert.Contains("<p class=\"start__error\" id=\"date-error\" role=\"alert\">Ngày giao hàng không hợp lệ.</p>", Html(await visitor.TextAsync(response)));
        Assert.Null(visitor.HamperToken);
    }

    [Fact]
    public async Task An_old_pickDate_field_does_not_replace_the_date_in_the_box()
    {
        var day = Earliest().AddDays(5);
        var visitor = new Visitor(fixture.Client());

        await visitor.PostAsync("/builder", new() { ["budget"] = "500000", ["deliveryDate"] = Iso(day), ["pickDate"] = Iso(Earliest()) });

        Assert.Equal(day, (await fixture.WithDbAsync(db => db.Hampers.SingleAsync(h => h.Token == visitor.HamperToken))).DeliveryDate);
    }

    // Step 1 has its own date box (day/month/year, builder-budget.ts); the admin's dd/mm/yyyy style stays shared.
    [Fact]
    public async Task The_page_loads_its_own_script_and_the_date_css_is_shared_with_the_admin()
    {
        var html = await new Visitor(fixture.Client()).PageAsync("/builder");
        Assert.Matches(@"<script type=""module"" src=""/js/builder-budget(\.[a-z0-9]+)?\.js""", html);

        var components = await File.ReadAllTextAsync(Path.Combine(RepoRoot.WebProject, "wwwroot", "css", "components.css"), TestContext.Current.CancellationToken);
        var admin = await File.ReadAllTextAsync(Path.Combine(RepoRoot.WebProject, "wwwroot", "css", "admin.css"), TestContext.Current.CancellationToken);
        Assert.Contains(".date-vi {", components);
        Assert.DoesNotContain(".date-vi {", admin);
    }
}
