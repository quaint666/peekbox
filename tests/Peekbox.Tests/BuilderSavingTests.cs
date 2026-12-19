using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Peekbox.Web.Data;
using Peekbox.Web.Formatting;
using Peekbox.Web.Services;

using static Peekbox.Tests.TestDates;

namespace Peekbox.Tests;

[Collection(DatabaseCollection.Name)]
public class BuilderSavingTests(PeekboxFixture fixture)
{
    // A visitor with a cookie jar that the test controls (so it can also send a forged cookie).
    private sealed class Visitor(HttpClient client)
    {
        public Dictionary<string, string> Cookies { get; } = [];

        public string? Token => Cookies.GetValueOrDefault(HamperCookie.Name);

        public List<string> LastSetCookies { get; private set; } = [];

        public async Task<HttpResponseMessage> GetAsync(string url)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, url);
            return await SendAsync(request);
        }

        // A page as decoded text (the tests compare words, not entities).
        public async Task<string> PageAsync(string url) => WebUtility.HtmlDecode(await (await GetAsync(url)).Content.ReadAsStringAsync());

        // Opens /builder first (to get the anti-forgery cookie and token), then posts the fields.
        public async Task<HttpResponseMessage> PostAsync(Dictionary<string, string> fields, bool withAntiForgeryToken = true)
        {
            var page = WebUtility.HtmlDecode(await (await GetAsync("/builder")).Content.ReadAsStringAsync());
            var form = new Dictionary<string, string>(fields);
            if (withAntiForgeryToken)
            {
                form["__RequestVerificationToken"] = Regex.Match(page, @"name=""__RequestVerificationToken"" type=""hidden"" value=""([^""]+)""").Groups[1].Value;
            }

            var request = new HttpRequestMessage(HttpMethod.Post, "/builder") { Content = new FormUrlEncodedContent(form) };
            return await SendAsync(request);
        }

        private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request)
        {
            if (Cookies.Count > 0)
            {
                request.Headers.Add("Cookie", string.Join("; ", Cookies.Select(c => $"{c.Key}={c.Value}")));
            }

            var response = await client.SendAsync(request);
            LastSetCookies = response.Headers.TryGetValues("Set-Cookie", out var values) ? values.ToList() : [];
            foreach (var setCookie in LastSetCookies)
            {
                var pair = setCookie.Split(';')[0].Split('=', 2);
                Cookies[pair[0]] = pair[1];
            }

            return response;
        }
    }

    private Visitor NewVisitor() =>
        new(fixture.Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = false }));

    private static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd");

    private Task<int> CountHampersAsync() => fixture.WithDbAsync(db => db.Hampers.CountAsync());

    private Task<Hamper> HamperAsync(string token) => fixture.WithDbAsync(db => db.Hampers.SingleAsync(h => h.Token == token));

    private static async Task<string> BodyAsync(HttpResponseMessage response) => WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

    // A day the app takes (a month ahead), as the browser sends it.
    private static readonly string Day = Iso(Delivery);

    // The budget field of step 1 (Budget.cshtml), up to its value.
    private static string BudgetField(string value) =>
        $"<input class=\"start__input\" id=\"budget\" name=\"budget\" inputmode=\"numeric\" autocomplete=\"off\" aria-describedby=\"budget-error\" value=\"{value}\"";

    private static string DateField(string value) =>
        $"id=\"delivery-date\" name=\"deliveryDate\" inputmode=\"numeric\" autocomplete=\"off\" maxlength=\"10\" placeholder=\"ngày/tháng/năm\" aria-describedby=\"date-error\" value=\"{value}\"";

    private static string Error(string id, string text) => $"<p class=\"start__error\" id=\"{id}\" role=\"alert\">{text}</p>";

    [Fact]
    public async Task A_good_budget_and_date_are_saved_and_the_visitor_goes_on_to_the_items()
    {
        var visitor = NewVisitor();
        var date = TodayInVietnam.AddDays(30);

        var response = await visitor.PostAsync(new() { ["budget"] = "500.000đ", ["deliveryDate"] = Iso(date) });

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/builder/chon-mon", response.Headers.Location?.OriginalString);
        Assert.NotNull(visitor.Token);
        var hamper = await HamperAsync(visitor.Token!);
        Assert.Equal(500_000, hamper.BudgetVnd);
        Assert.Equal(date, hamper.DeliveryDate);

        // Back on step 1, the fields show what was saved, with no warning.
        var html = await BodyAsync(await visitor.GetAsync("/builder"));
        Assert.Contains(BudgetField("500.000đ"), html);
        Assert.Contains(DateField(VnDate.Day(date)), html);
        Assert.Contains(Error("budget-error", ""), html);
        Assert.Contains(Error("date-error", ""), html);
        Assert.DoesNotContain("aria-invalid", html);
    }

    [Fact]
    public async Task A_date_typed_as_day_month_year_is_saved()
    {
        var visitor = NewVisitor();
        var date = TodayInVietnam.AddDays(30);

        var response = await visitor.PostAsync(new() { ["budget"] = "500000", ["deliveryDate"] = $"{date.Day}/{date.Month}/{date.Year}" });

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(date, (await HamperAsync(visitor.Token!)).DeliveryDate);
    }

    [Fact]
    public async Task The_cookie_is_a_host_cookie_lasts_180_days_and_is_secure_http_only_and_same_site_lax()
    {
        var visitor = NewVisitor();

        await visitor.PostAsync(new() { ["budget"] = "300000", ["deliveryDate"] = Day });

        var setCookie = Assert.Single(visitor.LastSetCookies, c => c.StartsWith(HamperCookie.Name + "=")).ToLowerInvariant();
        Assert.Contains("httponly", setCookie);
        Assert.Contains("samesite=lax", setCookie);
        Assert.Contains($"max-age={180 * 24 * 60 * 60}", setCookie);
        Assert.StartsWith("__host-peekbox_hamper=", setCookie, StringComparison.Ordinal);
        Assert.Contains("; secure", setCookie);   // always, even though the test site runs on plain http: the "__Host-" name needs it
        Assert.Contains("; path=/", setCookie);
        Assert.DoesNotContain("domain=", setCookie);
    }

    [Fact]
    public async Task The_cookie_is_a_long_random_code_that_differs_for_every_visitor()
    {
        var first = NewVisitor();
        var second = NewVisitor();

        await first.PostAsync(new() { ["budget"] = "300000", ["deliveryDate"] = Day });
        await second.PostAsync(new() { ["budget"] = "300000", ["deliveryDate"] = Day });

        Assert.True(first.Token!.Length >= 40, "the code should be long");
        Assert.NotEqual(first.Token, second.Token);
    }

    // The quick amounts only fill the field in the browser (builder-budget.ts); the old ?chon= address changes nothing.
    [Fact]
    public async Task An_old_chon_address_changes_nothing()
    {
        var visitor = NewVisitor();
        await visitor.PostAsync(new() { ["budget"] = "500000", ["deliveryDate"] = Day });

        var html = await visitor.PageAsync("/builder?chon=800000");

        Assert.Contains(BudgetField("500.000đ"), html);
        Assert.Equal(500_000, (await HamperAsync(visitor.Token!)).BudgetVnd);
    }

    // The old quick amount buttons saved at once; a request that still sends one saves what is in the field.
    [Fact]
    public async Task A_quick_amount_sent_by_an_old_form_is_ignored_and_the_typed_budget_is_saved()
    {
        var visitor = NewVisitor();
        var response = await visitor.PostAsync(new() { ["budget"] = "123", ["quickAmount"] = "800000", ["deliveryDate"] = Day });

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(123, (await HamperAsync(visitor.Token!)).BudgetVnd);
    }

    // Step 1 needs a date (decision 2026-12-19): with none, the page comes back with the warning, the typed budget is
    // kept and nothing is saved, the same as the check in the browser.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task A_budget_with_no_date_shows_the_date_warning_keeps_the_budget_and_saves_nothing(string? date)
    {
        var visitor = NewVisitor();
        var before = await CountHampersAsync();
        var fields = new Dictionary<string, string> { ["budget"] = "500000" };
        if (date is not null)
        {
            fields["deliveryDate"] = date;
        }

        var response = await visitor.PostAsync(fields);
        var html = await BodyAsync(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(Error("date-error", "Ngày giao hàng không hợp lệ."), html);
        Assert.Contains(Error("budget-error", ""), html);
        Assert.Contains(BudgetField("500.000đ"), html);
        Assert.Contains(DateField("") + " aria-invalid=\"true\"", html);
        Assert.Null(visitor.Token);
        Assert.DoesNotContain(visitor.LastSetCookies, c => c.StartsWith(HamperCookie.Name + "=", StringComparison.Ordinal));
        Assert.Equal(before, await CountHampersAsync());
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("500,000")]
    [InlineData("1.5")]       // a typo, not 15đ
    [InlineData("99999999999999999999")]
    public async Task A_bad_budget_shows_a_warning_keeps_what_was_typed_and_saves_nothing(string typed)
    {
        var visitor = NewVisitor();
        var before = await CountHampersAsync();

        var response = await visitor.PostAsync(new() { ["budget"] = typed, ["deliveryDate"] = Day });
        var html = await BodyAsync(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(Error("budget-error", "Nhập ngân sách bằng số, ví dụ 500.000đ."), html);
        Assert.Contains(BudgetField(typed) + " aria-invalid=\"true\"", html);
        Assert.Contains(DateField(VnDate.Day(Delivery)), html);   // the good date is kept as well
        Assert.Null(visitor.Token);
        Assert.Equal(before, await CountHampersAsync());
    }

    [Theory]
    [InlineData(-1, "Ngày giao hàng sớm nhất là ngày mai.")]     // yesterday
    [InlineData(0, "Ngày giao hàng sớm nhất là ngày mai.")]      // today
    [InlineData(367, "Ngày giao hàng muộn nhất là sau 1 năm kể từ hôm nay.")]
    public async Task A_date_outside_the_limits_shows_a_warning_keeps_what_was_typed_and_saves_nothing(int daysFromToday, string message)
    {
        var visitor = NewVisitor();
        var before = await CountHampersAsync();
        var typed = Iso(TodayInVietnam.AddDays(daysFromToday));

        var response = await visitor.PostAsync(new() { ["budget"] = "500000", ["deliveryDate"] = typed });
        var html = await BodyAsync(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(Error("date-error", message), html);
        Assert.Contains(DateField(typed), html);
        Assert.Contains(Error("budget-error", ""), html);
        Assert.Equal(before, await CountHampersAsync());
    }

    [Theory]
    [InlineData("31/02/2027")]
    [InlineData("abc")]
    [InlineData("15-01-2027")]
    public async Task A_date_that_cannot_be_read_shows_the_invalid_date_warning(string typed)
    {
        var visitor = NewVisitor();

        var html = await BodyAsync(await visitor.PostAsync(new() { ["budget"] = "500000", ["deliveryDate"] = typed }));

        Assert.Contains(Error("date-error", "Ngày giao hàng không hợp lệ."), html);
        Assert.Contains(DateField(typed), html);
    }

    [Fact]
    public async Task Both_problems_show_both_warnings()
    {
        var visitor = NewVisitor();

        var html = await BodyAsync(await visitor.PostAsync(new() { ["budget"] = "abc", ["deliveryDate"] = Iso(TodayInVietnam) }));

        Assert.Contains(Error("budget-error", "Nhập ngân sách bằng số, ví dụ 500.000đ."), html);
        Assert.Contains(Error("date-error", "Ngày giao hàng sớm nhất là ngày mai."), html);
    }

    [Fact]
    public async Task A_second_save_with_the_same_cookie_updates_the_same_row()
    {
        var visitor = NewVisitor();
        await visitor.PostAsync(new() { ["budget"] = "300000", ["deliveryDate"] = Day });
        var token = visitor.Token!;
        var after_first = await CountHampersAsync();

        await visitor.PostAsync(new() { ["budget"] = "1.000.000đ", ["deliveryDate"] = Day });

        Assert.Equal(token, visitor.Token);
        Assert.Equal(after_first, await CountHampersAsync());
        var hamper = await HamperAsync(token);
        Assert.Equal(1_000_000, hamper.BudgetVnd);
        Assert.True(hamper.UpdatedAt >= hamper.CreatedAt);
    }

    [Fact]
    public async Task A_cookie_that_names_no_row_is_ignored_and_never_becomes_the_token_of_a_new_row()
    {
        var visitor = NewVisitor();
        visitor.Cookies[HamperCookie.Name] = "forged-token-that-the-server-never-made";

        var emptyPage = await BodyAsync(await visitor.GetAsync("/builder"));
        await visitor.PostAsync(new() { ["budget"] = "500000", ["deliveryDate"] = Day });

        Assert.Contains(BudgetField(""), emptyPage);
        Assert.NotEqual("forged-token-that-the-server-never-made", visitor.Token);
        Assert.Equal(500_000, (await HamperAsync(visitor.Token!)).BudgetVnd);
        Assert.False(await fixture.WithDbAsync(db => db.Hampers.AnyAsync(h => h.Token == "forged-token-that-the-server-never-made")));
    }

    [Fact]
    public async Task A_very_long_cookie_value_does_not_break_the_page()
    {
        var visitor = NewVisitor();
        visitor.Cookies[HamperCookie.Name] = new string('x', 2000);

        var response = await visitor.GetAsync("/builder");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task A_post_without_the_anti_forgery_token_is_refused_and_saves_nothing()
    {
        var visitor = NewVisitor();
        var before = await CountHampersAsync();

        var response = await visitor.PostAsync(new() { ["budget"] = "500000", ["deliveryDate"] = Day }, withAntiForgeryToken: false);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(before, await CountHampersAsync());
    }

    // Nothing is filled in for the visitor (decision 2026-12-19: human inputs are never auto-filled).
    [Fact]
    public async Task A_visitor_with_no_cookie_sees_empty_fields()
    {
        var html = await BodyAsync(await NewVisitor().GetAsync("/builder"));

        Assert.Contains(BudgetField(""), html);
        Assert.Contains(DateField(""), html);
        Assert.DoesNotContain("aria-pressed=\"true\"", html);
    }
}
