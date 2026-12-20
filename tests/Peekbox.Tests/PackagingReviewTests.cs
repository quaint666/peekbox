using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Peekbox.Web.Data;
using Peekbox.Web.Services;

namespace Peekbox.Tests;

// The packaging (F33) and "Xem lại hộp quà" (F24); the review page itself is ReviewPageTests. Budget 500.000đ, delivery
// 15/01/2027. Amounts are written out on purpose: a test that worked them out with Pricing would agree with a mistake in
// it. Seed: Trà sen 180.000 (expires 31/12/2027), Hạt điều rang muối 150.000, Mứt gừng 90.000 (expires 31/03/2027).
// Packaging: kraft 0, hard box with bow 40.000, rattan basket 70.000.
[Collection(DatabaseCollection.Name)]
public class PackagingReviewTests(PeekboxFixture fixture)
{
    private static readonly DateOnly Delivery = new(2027, 1, 15);

    private sealed class Visitor(HttpClient client, string? hamperToken)
    {
        private string _antiForgeryCookie = "";
        private string _formToken = "";

        public string? HamperToken => hamperToken;

        public Task<HttpResponseMessage> GetAsync(string path) => SendAsync(new HttpRequestMessage(HttpMethod.Get, path));

        // Reads a page (and its anti-forgery token); the text comes back decoded, with runs of spaces made one.
        public async Task<string> PageAsync(string path)
        {
            var response = await GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var raw = await response.Content.ReadAsStringAsync();
            if (response.Headers.TryGetValues("Set-Cookie", out var cookies))
            {
                _antiForgeryCookie = cookies.FirstOrDefault(c => c.Contains("Antiforgery", StringComparison.Ordinal))?.Split(';')[0] ?? _antiForgeryCookie;
            }

            _formToken = Regex.Match(raw, @"name=""__RequestVerificationToken"" type=""hidden"" value=""([^""]+)""").Groups[1].Value;
            return raw;
        }

        public async Task<HttpResponseMessage> PostAsync(string path, Dictionary<string, string> fields, bool withToken = true)
        {
            if (_formToken.Length == 0)
            {
                await PageAsync("/builder/chon-mon");
            }

            if (withToken)
            {
                fields["__RequestVerificationToken"] = _formToken;
            }

            return await SendAsync(new HttpRequestMessage(HttpMethod.Post, path) { Content = new FormUrlEncodedContent(fields) });
        }

        public Task<HttpResponseMessage> AddAsync(string slug, int quantity) =>
            PostAsync("/builder/quantity", new() { ["slug"] = slug, ["quantity"] = quantity.ToString(CultureInfo.InvariantCulture) });

        private Task<HttpResponseMessage> SendAsync(HttpRequestMessage request)
        {
            var cookies = new[] { hamperToken is null ? "" : $"{HamperCookie.Name}={hamperToken}", _antiForgeryCookie }.Where(c => c.Length > 0).ToList();
            if (cookies.Count > 0)
            {
                request.Headers.Add("Cookie", string.Join("; ", cookies));
            }

            return client.SendAsync(request);
        }
    }

    private async Task<Visitor> VisitorAsync(params (string Slug, int Quantity)[] lines)
    {
        var token = Guid.NewGuid().ToString("N");
        await fixture.WithDbAsync(db =>
        {
            db.Hampers.Add(new Hamper { Token = token, BudgetVnd = 500_000, DeliveryDate = Delivery, CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow });
            return db.SaveChangesAsync();
        });
        var visitor = new Visitor(fixture.Client(), token);
        foreach (var (slug, quantity) in lines)
        {
            await visitor.AddAsync(slug, quantity);
        }

        return visitor;
    }

    private Task<string?> PackagingOfAsync(Visitor visitor) =>
        fixture.WithDbAsync(db => db.Hampers.Where(h => h.Token == visitor.HamperToken).Select(h => h.PackagingId).SingleAsync());

    private static string Text(string html) => WebUtility.HtmlDecode(Regex.Replace(html, @"\s+", " "));

    private static string Panel(string html) => Regex.Match(html, @"<aside class=""box-panel""[\s\S]*?</aside>").Value;

    [Fact]
    public async Task With_an_item_in_the_box_packaging_opens_with_kraft_chosen_and_continue_is_on()
    {
        var html = Text(await (await VisitorAsync(("tra-sen", 1))).PageAsync("/builder/chon-mon"));

        Assert.DoesNotContain("id=\"packaging-lock\"", html);
        Assert.Contains("<form id=\"dong-goi-form\" method=\"post\" action=\"/builder/packaging\">", html);
        Assert.Contains("value=\"kraft\" checked=\"checked\">", html);
        Assert.Contains("<span class=\"packaging-option__name\">Hộp cứng có nơ</span>", html);
        Assert.Contains("<span class=\"packaging-option__fee\">Miễn phí</span>", html);
        Assert.Contains("<span class=\"packaging-option__fee\">+40.000đ</span>", html);
        Assert.Contains("<span class=\"packaging-option__fee\">+70.000đ</span>", html);
        Assert.Contains("<p class=\"box-pack__line\"><span>Cách gói quà: <strong>Hộp giấy kraft</strong></span>", Panel(html));
        Assert.Contains("<dt>Tổng tiền cả hộp</dt><dd>180.000đ</dd>", Panel(html));   // kraft is free
        Assert.Contains("<button type=\"submit\" class=\"btn btn--primary box-panel__next\" form=\"dong-goi-form\" name=\"next\" value=\"review\">Xem lại hộp quà</button>", html);
    }

    [Fact]
    public async Task Choosing_a_packaging_saves_it_and_takes_its_fee_from_the_budget()
    {
        var visitor = await VisitorAsync(("tra-sen", 1));

        var response = await visitor.PostAsync("/builder/packaging", new() { ["packaging"] = "hard-bow" });

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/builder/chon-mon#dong-goi", response.Headers.Location?.OriginalString);
        Assert.Equal("hard-bow", await PackagingOfAsync(visitor));
        var html = Text(await visitor.PageAsync("/builder/chon-mon"));
        Assert.Contains("value=\"hard-bow\" checked=\"checked\">", html);
        var panel = Panel(html);
        Assert.Contains("Cách gói quà: <strong>Hộp cứng có nơ</strong>", panel);
        Assert.Contains("Còn <strong>280.000đ</strong> để chọn thêm món", panel);   // 500.000 − 180.000 − 40.000: the budget covers the packaging too
        Assert.Contains("<dt>Tổng tiền cả hộp</dt><dd>220.000đ</dd>", panel);       // 180.000 + 40.000
    }

    private Task SetBudgetAsync(Visitor visitor, long budgetVnd) =>
        fixture.WithDbAsync(db => db.Hampers.Where(h => h.Token == visitor.HamperToken).ExecuteUpdateAsync(u => u.SetProperty(h => h.BudgetVnd, budgetVnd)));

    private async Task<List<(string Slug, int Quantity)>> LinesOfAsync(Visitor visitor)
    {
        var rows = await fixture.WithDbAsync(db => db.HamperItems.Where(l => l.Hamper!.Token == visitor.HamperToken).OrderBy(l => l.ProductId)
            .Select(l => new { l.Product!.Slug, l.Quantity }).ToListAsync());
        return rows.Select(r => (r.Slug, r.Quantity)).ToList();
    }

    // Decision 2026-12-20: the budget covers the packaging. 2 × Trà sen + Mứt gừng = 450.000, so 50.000 is left for packaging:
    // the hard box (40.000) fits, the rattan basket (70.000) would go 20.000 over and is off.
    [Fact]
    public async Task A_packaging_that_does_not_fit_in_the_budget_is_off_and_says_how_far_over()
    {
        var html = Text(await (await VisitorAsync(("tra-sen", 2), ("mut-gung", 1))).PageAsync("/builder/chon-mon"));

        Assert.Contains("<label class=\"packaging-option packaging-option--off\" for=\"dong-goi-rattan\">", html);
        Assert.Contains("value=\"rattan\" disabled=\"disabled\" aria-describedby=\"dong-goi-rattan-vuot\">", html);
        Assert.Contains("<span class=\"packaging-option__over\" id=\"dong-goi-rattan-vuot\">Vượt ngân sách 20.000đ</span>", html);
        Assert.Contains("<label class=\"packaging-option\" for=\"dong-goi-hard-bow\">", html);
        Assert.Contains("value=\"hard-bow\">", html);
        Assert.Contains("value=\"kraft\" checked=\"checked\">", html);
        Assert.Single(Regex.Matches(html, "packaging-option__over"));
    }

    [Fact]
    public async Task A_packaging_that_does_not_fit_is_refused_and_the_page_comes_back_unchanged()
    {
        var visitor = await VisitorAsync(("tra-sen", 2), ("mut-gung", 1));

        var refused = await visitor.PostAsync("/builder/packaging", new() { ["packaging"] = "rattan" });
        Assert.Equal(HttpStatusCode.Redirect, refused.StatusCode);
        Assert.Equal("/builder/chon-mon#dong-goi", refused.Headers.Location?.OriginalString);
        Assert.Null(await PackagingOfAsync(visitor));

        // "Tiếp tục" with it (only an old page can send it): nothing saved, on to the review page at its packaging card.
        var next = await visitor.PostAsync("/builder/packaging", new() { ["packaging"] = "rattan", ["next"] = "review" });
        Assert.Equal("/builder/review#cach-goi", next.Headers.Location?.OriginalString);
        Assert.Null(await PackagingOfAsync(visitor));

        var fits = await visitor.PostAsync("/builder/packaging", new() { ["packaging"] = "hard-bow" });
        Assert.Equal("/builder/chon-mon#dong-goi", fits.Headers.Location?.OriginalString);
        Assert.Equal("hard-bow", await PackagingOfAsync(visitor));
    }

    // A box already over the budget (it was lowered after the packaging was chosen) can still get cheaper, as an item can
    // always be taken out; a dearer packaging stays refused.
    [Fact]
    public async Task A_box_over_the_budget_can_take_a_cheaper_packaging_but_not_a_dearer_one()
    {
        var visitor = await VisitorAsync(("tra-sen", 2));
        await visitor.PostAsync("/builder/packaging", new() { ["packaging"] = "hard-bow" });
        await SetBudgetAsync(visitor, 380_000);   // 360.000 + 40.000 = 400.000: 20.000 over

        var html = Text(await visitor.PageAsync("/builder/chon-mon"));
        Assert.Contains("value=\"kraft\">", html);   // cheaper: on
        Assert.Contains("value=\"hard-bow\" checked=\"checked\">", html);
        Assert.Contains("<span class=\"packaging-option__over\" id=\"dong-goi-rattan-vuot\">Vượt ngân sách 50.000đ</span>", html);

        await visitor.PostAsync("/builder/packaging", new() { ["packaging"] = "rattan" });
        Assert.Equal("hard-bow", await PackagingOfAsync(visitor));
        await visitor.PostAsync("/builder/packaging", new() { ["packaging"] = "kraft" });
        Assert.Equal("kraft", await PackagingOfAsync(visitor));

        // Now kraft is saved, the hard box (380.000 − 360.000 = 20.000 left) is off too.
        var after = Text(await visitor.PageAsync("/builder/chon-mon"));
        Assert.Contains("<span class=\"packaging-option__over\" id=\"dong-goi-hard-bow-vuot\">Vượt ngân sách 20.000đ</span>", after);
        await visitor.PostAsync("/builder/packaging", new() { ["packaging"] = "hard-bow" });
        Assert.Equal("kraft", await PackagingOfAsync(visitor));
    }

    // 2 × Trà sen and the rattan basket: 430.000, so 70.000 is left. Mứt gừng (90.000) fitted when the budget covered the
    // goods only (140.000 left); now it is over by 20.000: its card says so, the server refuses it, and "Vừa ngân sách" hides it.
    [Fact]
    public async Task The_packaging_takes_its_share_before_an_item_is_added()
    {
        var visitor = await VisitorAsync(("tra-sen", 2));
        await visitor.PostAsync("/builder/packaging", new() { ["packaging"] = "rattan" });
        Assert.Equal("rattan", await PackagingOfAsync(visitor));

        await visitor.AddAsync("mut-gung", 1);
        Assert.Equal([("tra-sen", 2)], await LinesOfAsync(visitor));

        var html = Text(await visitor.PageAsync("/builder/chon-mon"));
        Assert.Contains("id=\"mon-mut-gung-vi-sao\">Vượt ngân sách 20.000đ</p>", html);
        var fit = Text(await visitor.PageAsync("/builder/chon-mon?fit=true"));
        Assert.Contains("Còn <strong>70.000đ</strong> để chọn thêm món", Panel(fit));
        Assert.DoesNotContain("id=\"mon-mut-gung\"", fit);
    }

    // With the last item out the packaging choice goes too (as "Xóa hộp"): a dear packaging the visitor can no longer see
    // must not keep part of the budget for the next first item.
    [Fact]
    public async Task Taking_the_last_item_out_clears_the_packaging_choice()
    {
        var visitor = await VisitorAsync(("tra-sen", 1));
        await visitor.PostAsync("/builder/packaging", new() { ["packaging"] = "rattan" });
        Assert.Equal("rattan", await PackagingOfAsync(visitor));

        await visitor.AddAsync("tra-sen", 0);

        Assert.Null(await PackagingOfAsync(visitor));
        var fit = Text(await visitor.PageAsync("/builder/chon-mon?fit=true"));
        Assert.Contains("Còn <strong>500.000đ</strong> để chọn thêm món", Panel(fit));
        Assert.Contains("id=\"packaging-lock\"", fit);
    }

    [Fact]
    public async Task Continue_saves_the_packaging_on_screen_and_opens_the_review_page()
    {
        var visitor = await VisitorAsync(("tra-sen", 1));

        var response = await visitor.PostAsync("/builder/packaging", new() { ["packaging"] = "rattan", ["next"] = "review" });

        Assert.Equal("/builder/review", response.Headers.Location?.OriginalString);
        Assert.Equal("rattan", await PackagingOfAsync(visitor));
    }

    [Fact]
    public async Task An_unknown_packaging_an_empty_box_or_a_missing_token_saves_nothing()
    {
        var visitor = await VisitorAsync(("tra-sen", 1));
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.PostAsync("/builder/packaging", new() { ["packaging"] = "vali" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await visitor.PostAsync("/builder/packaging", new() { ["packaging"] = "rattan" }, withToken: false)).StatusCode);
        Assert.Null(await PackagingOfAsync(visitor));

        var empty = await VisitorAsync();
        var response = await empty.PostAsync("/builder/packaging", new() { ["packaging"] = "rattan" });
        Assert.Equal("/builder", response.Headers.Location?.OriginalString);
        Assert.Null(await PackagingOfAsync(empty));
    }

    [Fact]
    public async Task Every_state_is_well_formed()
    {
        var visitor = await VisitorAsync(("tra-sen", 2), ("mut-gung", 1));
        BuilderItemsTests.AssertWellFormed("builder with packaging", await visitor.PageAsync("/builder/chon-mon"));
        BuilderItemsTests.AssertWellFormed("review", await visitor.PageAsync("/builder/review"));
        await fixture.WithDbAsync(db => db.Hampers.Where(h => h.Token == visitor.HamperToken)
            .ExecuteUpdateAsync(s => s.SetProperty(h => h.DeliveryDate, new DateOnly(2027, 3, 28))));
        BuilderItemsTests.AssertWellFormed("review, blocked", await visitor.PageAsync("/builder/review"));
        var empty = await VisitorAsync();
        BuilderItemsTests.AssertWellFormed("review, empty", await empty.PageAsync("/builder/review"));
    }
}
