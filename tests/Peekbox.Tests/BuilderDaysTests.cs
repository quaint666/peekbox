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

// The day chips of the builder (wave 5): the ten days from the earliest one, a free day saves the budget and that day at once, and a day that
// is closed or full in every window is off and says "Kín".
[Collection(DatabaseCollection.Name)]
public class BuilderDaysTests(PeekboxFixture fixture)
{
    private static string Html(string html) => WebUtility.HtmlDecode(html);

    private DateOnly Earliest() { using var scope = fixture.Factory.Services.CreateScope(); return scope.ServiceProvider.GetRequiredService<BuilderLimits>().Earliest; }

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static List<(string Label, bool Free, string Value)> Chips(string html) =>
        Regex.Matches(html, @"<button type=""(submit|button)"" class=""date-days__day[^""]*""(?: name=""pickDate"" value=""([\d-]+)"")?[^>]*>([^<]+)</button>")
            .Select(m => (m.Groups[3].Value, m.Groups[1].Value == "submit", m.Groups[2].Value)).ToList();

    [Fact]
    public async Task Ten_chips_from_the_earliest_day_with_the_weekday_and_the_day_and_month()
    {
        var first = Earliest();
        var html = Html(await new Visitor(fixture.Client()).PageAsync("/builder"));

        var chips = Chips(html);
        Assert.Equal(10, chips.Count);
        for (var i = 0; i < 10; i++)
        {
            var day = first.AddDays(i);
            var weekday = day.DayOfWeek == DayOfWeek.Sunday ? "CN" : $"T{(int)day.DayOfWeek + 1}";
            Assert.Equal($"{weekday} {day:dd/MM}", chips[i].Label.Replace(" · Kín", ""));
        }

        Assert.Equal(Iso(first), chips[0].Value);
        Assert.Contains("<span class=\"field__label\" id=\"date-days-ten\">Ngày giao gần nhất</span>", html);
        Assert.Contains("“Kín” là ngày đã đủ đơn hoặc cửa hàng không nhận giao.", html);
    }

    [Fact]
    public async Task A_closed_day_is_off_and_says_Kin_and_the_others_can_be_pressed()
    {
        var closed = Earliest().AddDays(2);
        await fixture.WithDbAsync(db => db.DeliveryDays.AddAsync(new DeliveryDay { Date = closed, Kind = DeliveryDayKind.Closed, UpdatedAt = DateTimeOffset.UtcNow }).AsTask().ContinueWith(_ => db.SaveChangesAsync()).Unwrap());
        try
        {
            var html = Html(await new Visitor(fixture.Client()).PageAsync("/builder"));
            var chips = Chips(html);

            Assert.False(chips[2].Free);
            Assert.EndsWith(" · Kín", chips[2].Label);
            Assert.Contains($"disabled aria-label=\"Ngày {VnDate.Day(closed)} đã kín\"", html);
            Assert.Equal([true, true, false, true, true, true, true, true, true, true], chips.Select(c => c.Free));
            Assert.DoesNotContain($"value=\"{Iso(closed)}\"", html);   // no way to send it from the page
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

    [Fact]
    public async Task Pressing_a_free_day_saves_the_budget_and_that_day_and_marks_it()
    {
        var day = Earliest().AddDays(1);
        var visitor = new Visitor(fixture.Client());

        var response = await visitor.PostAsync("/builder", new() { ["budget"] = "500000", ["deliveryDate"] = "", ["pickDate"] = Iso(day) });

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var html = Html(await visitor.PageAsync("/builder"));
        Assert.Contains($"value=\"{Iso(day)}\"", html);   // the date box now holds it
        Assert.Matches($@"aria-current=""date"" aria-label=""Chọn ngày {Regex.Escape(VnDate.Day(day))}""", html);
        Assert.Single(Regex.Matches(html, @"aria-current=""date"""));
    }

    [Theory]
    [InlineData("2020-01-01")]       // in the past
    [InlineData("not-a-day")]
    [InlineData("31/12/2027")]       // not the yyyy-mm-dd a chip sends
    public async Task A_day_that_is_not_allowed_is_refused_like_a_typed_one_and_nothing_is_saved(string pick)
    {
        var visitor = new Visitor(fixture.Client());

        var response = await visitor.PostAsync("/builder", new() { ["budget"] = "500000", ["deliveryDate"] = "", ["pickDate"] = pick });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);   // the page again, with the message
        Assert.Matches(@"Ngày giao hàng", Html(await visitor.TextAsync(response)));
        Assert.Null(visitor.HamperToken);
    }

    [Fact]
    public async Task An_empty_budget_with_a_chip_keeps_the_chosen_day_in_the_box_and_says_what_is_wrong_with_the_budget()
    {
        var day = Earliest().AddDays(1);
        var visitor = new Visitor(fixture.Client());

        var response = await visitor.PostAsync("/builder", new() { ["budget"] = "abc", ["deliveryDate"] = "", ["pickDate"] = Iso(day) });
        var html = Html(await visitor.TextAsync(response));

        Assert.Contains("Nhập ngân sách bằng số, ví dụ 500.000đ.", html);
        Assert.Contains($"value=\"{Iso(day)}\"", html);
        Assert.Null(visitor.HamperToken);
    }

    [Fact]
    public async Task The_page_loads_the_script_that_writes_dates_as_dd_mm_yyyy_and_the_css_is_shared_with_the_admin()
    {
        var html = await new Visitor(fixture.Client()).PageAsync("/builder");
        Assert.Matches(@"<script type=""module"" src=""/js/vi-dates(\.[a-z0-9]+)?\.js", html);

        var components = await File.ReadAllTextAsync(Path.Combine(RepoRoot.WebProject, "wwwroot", "css", "components.css"), TestContext.Current.CancellationToken);
        var admin = await File.ReadAllTextAsync(Path.Combine(RepoRoot.WebProject, "wwwroot", "css", "admin.css"), TestContext.Current.CancellationToken);
        Assert.Contains(".date-vi {", components);
        Assert.DoesNotContain(".date-vi {", admin);
    }
}
