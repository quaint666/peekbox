using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Peekbox.Web.Data;
using Peekbox.Web.Services;

namespace Peekbox.Tests;

// "Thêm", − and + on /builder and "Hộp của bạn" (F20, F21, F23). Budget 500.000đ, delivery 15/01/2027. The amounts are
// written out on purpose: a test that worked them out with Pricing would agree with a mistake in it.
// Seed prices: Trà sen 180.000, Hạt điều 150.000, Mứt gừng 90.000, Kẹo dừa 55.000 (stock 5), Muối tôm 50.000.
[Collection(DatabaseCollection.Name)]
public class BuilderBoxTests(PeekboxFixture fixture)
{
    private static readonly DateOnly Delivery = new(2027, 1, 15);
    private const string StepTwo = "/builder/chon-mon";

    private async Task<Visitor> VisitorAsync(long budget = 500_000, DateOnly? delivery = null)
    {
        var token = Guid.NewGuid().ToString("N");
        await fixture.WithDbAsync(db =>
        {
            db.Hampers.Add(new Hamper { Token = token, BudgetVnd = budget, DeliveryDate = delivery ?? Delivery, CreatedAt = TestClock.Instance.GetUtcNow(), UpdatedAt = TestClock.Instance.GetUtcNow() });
            return db.SaveChangesAsync();
        });
        return new Visitor(fixture.Client(), token);
    }

    // What the box costs now: the goods and the fee of the packaging it has (0 when none is chosen).
    private async Task<long> CostAsync(Visitor visitor)
    {
        var goods = await fixture.WithDbAsync(db => db.HamperItems.Where(l => l.Hamper!.Token == visitor.HamperToken).SumAsync(l => l.Quantity * l.Product!.PriceVnd));
        var fee = await fixture.WithDbAsync(db => db.Hampers.Where(h => h.Token == visitor.HamperToken).Select(h => h.Packaging == null ? 0 : h.Packaging.FeeVnd).SingleAsync());
        return goods + fee;
    }

    // Requests that arrive together, each from a visitor of its own (as two tabs are) holding the same hamper cookie.
    private Task<HttpResponseMessage[]> TogetherAsync(Visitor visitor, params Func<Visitor, Task<HttpResponseMessage>>[] requests) =>
        Task.WhenAll(requests.Select(request => request(new Visitor(fixture.Client(), visitor.HamperToken))));

    // The budget is a hard cap, also for requests at the same moment: each of these fits alone (260.000 to 320.000 of 500.000)
    // and no two fit together, yet 4 of 4 were added when each checked the box before any had written (decision 2026-11-11).
    [Fact]
    public async Task Adds_that_arrive_together_never_take_the_box_past_the_budget()
    {
        var visitor = await VisitorAsync();
        var slugs = new[] { "hat-hon-hop", "mat-ong-rung", "banh-trung-thu-thap-cam", "socola-truffle-hop-tim" };

        await TogetherAsync(visitor, slugs.Select<string, Func<Visitor, Task<HttpResponseMessage>>>(slug => v => v.SetQuantityAsync("/builder/quantity", slug, 1)).ToArray());

        Assert.Single(await LinesAsync(visitor));
        Assert.True(await CostAsync(visitor) <= 500_000);
    }

    // The same for an add and a packaging at the same moment: the box holds 260.000, an item of 240.000 fits (kraft costs 0),
    // and so does the hard box (40.000), but not both (260.000 + 240.000 + 40.000 is over 500.000). Twelve boxes at once, because
    // which request reads first depends on timing, and one box did not always show it.
    [Fact]
    public async Task An_add_and_a_packaging_that_arrive_together_never_take_the_box_past_the_budget()
    {
        var visitors = new List<Visitor>();
        for (var i = 0; i < 12; i++)
        {
            var visitor = await VisitorAsync();
            await visitor.SetQuantityAsync("/builder/quantity", "hat-hon-hop", 1);
            visitors.Add(visitor);
        }

        await Task.WhenAll(visitors.Select(visitor => TogetherAsync(visitor,
            v => v.SetQuantityAsync("/builder/quantity", "nuoc-yen-6-hu", 1),
            v => v.PostAsync("/builder/packaging", new() { ["packaging"] = "hard-bow" }))));

        foreach (var visitor in visitors)
        {
            Assert.True(await CostAsync(visitor) <= 500_000);
        }
    }

    private Task<Dictionary<string, int>> LinesAsync(Visitor visitor) =>
        fixture.WithDbAsync(db => db.HamperItems.Where(l => l.Hamper!.Token == visitor.HamperToken)
            .Select(l => new { l.Product!.Slug, l.Quantity }).ToDictionaryAsync(l => l.Slug, l => l.Quantity));

    private static string Card(string html, string slug) => Regex.Match(html, $@"<li class=""item-card pick-card[^""]*"" id=""mon-{slug}"">[\s\S]*?</li>").Value;

    private static string Panel(string html) => Regex.Match(html, @"<aside class=""box-panel"" id=""hop-cua-ban""[\s\S]*?</aside>").Value;

    // The slip's numbers as the visitor reads them (2026-12-20 redesign): the total, "Còn X để chọn thêm món", "Vượt ngân sách X".
    private static string Total(string html) => Regex.Match(Panel(html), @"<dt>Tổng tiền cả hộp</dt><dd>([^<]*)</dd>").Groups[1].Value;

    private static string Left(string html) => Regex.Match(Panel(html), @"box-sums__row--left"">Còn <strong>([^<]*)</strong> để chọn thêm món").Groups[1].Value;

    private static string Over(string html) => Regex.Match(Panel(html), @"box-sums__row--over"">Vượt ngân sách <strong>([^<]*)</strong>").Groups[1].Value;

    // Why a card cannot be added, written under it (empty when it can).
    private static string Reason(string html, string slug) => Regex.Match(html, $@"id=""mon-{slug}-vi-sao"">([^<]*)</p>").Groups[1].Value;

    private static string Line(string name, string price) => $@"<span class=""box-line__name"">{name}</span>\s*<span class=""box-line__price"">{price}</span>";

    [Fact]
    public async Task Them_puts_one_in_the_box_and_the_card_shows_its_amount_and_the_panel_the_line()
    {
        var visitor = await VisitorAsync();

        var response = await visitor.SetQuantityAsync("/builder/quantity", "tra-sen", 1);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/builder/chon-mon#mon-tra-sen", response.Headers.Location?.OriginalString);
        Assert.Equal(new Dictionary<string, int> { ["tra-sen"] = 1 }, await LinesAsync(visitor));

        var html = await visitor.PageAsync(StepTwo);
        var card = Card(html, "tra-sen");
        Assert.Contains("<span class=\"qty__count\">1</span>", card);
        Assert.Contains("aria-label=\"Bớt một Trà sen\"", card);
        Assert.DoesNotContain("data-qty-step=\"add\"", card);
        Assert.Matches(Line("Trà sen", "180.000đ"), Panel(html));
        Assert.Equal("320.000đ", Left(html));
        Assert.Equal("180.000đ", Total(html));
        Assert.DoesNotContain("id=\"packaging-lock\"", html);   // the packaging opens with the first item
        Assert.Contains("id=\"dong-goi\"", Panel(html));
        Assert.Contains("Trong hộp: 1 món, còn 320.000đ", html);   // the phone bar
    }

    [Fact]
    public async Task An_empty_box_says_so_and_keeps_packaging_locked_and_continue_off()
    {
        var html = await (await VisitorAsync()).PageAsync(StepTwo);

        Assert.Contains("<p class=\"box-panel__empty\">Món bạn chọn sẽ hiện ở đây.</p>", html);
        Assert.Contains("<p class=\"box-panel__locked\" id=\"packaging-lock\">Chọn ít nhất 1 món để chọn cách gói quà.</p>", html);
        Assert.Equal("500.000đ", Left(html));
        Assert.Equal("0đ", Total(html));
        Assert.Contains("<button type=\"button\" class=\"btn btn--primary box-panel__next\" disabled aria-describedby=\"next-empty\">Xem lại hộp quà</button>", html);
        Assert.Contains("<p class=\"box-panel__soon\" id=\"next-empty\">Chọn ít nhất 1 món để tiếp tục.</p>", html);
        Assert.DoesNotContain("id=\"dong-goi\"", html);
        Assert.Contains("data-qty-step=\"add\"", Card(html, "tra-sen"));
    }

    [Fact]
    public async Task Plus_and_minus_change_the_amount_and_minus_at_one_takes_it_out_and_brings_Them_back()
    {
        var visitor = await VisitorAsync();
        await visitor.SetQuantityAsync("/builder/quantity", "tra-sen", 1);
        await visitor.SetQuantityAsync("/builder/quantity", "tra-sen", 2);

        var two = await visitor.PageAsync(StepTwo);
        Assert.Contains("<span class=\"qty__count\">2</span>", Card(two, "tra-sen"));
        Assert.Matches(Line("Trà sen", "360.000đ"), Panel(two));   // the line, not the unit price
        Assert.Contains("name=\"quantity\" value=\"1\" aria-label=\"Bớt một Trà sen\"", Card(two, "tra-sen"));
        Assert.Contains("name=\"quantity\" value=\"3\" aria-label=\"Thêm một Trà sen\"", Card(two, "tra-sen"));

        await visitor.SetQuantityAsync("/builder/quantity", "tra-sen", 1);
        await visitor.SetQuantityAsync("/builder/quantity", "tra-sen", 0);

        Assert.Empty(await LinesAsync(visitor));
        var none = await visitor.PageAsync(StepTwo);
        Assert.Contains("data-qty-step=\"add\"", Card(none, "tra-sen"));
        Assert.Contains("Món bạn chọn sẽ hiện ở đây.", none);
    }

    [Fact]
    public async Task The_budget_is_a_hard_cap_and_costing_exactly_what_is_left_is_fine()
    {
        var visitor = await VisitorAsync();
        await visitor.SetQuantityAsync("/builder/quantity", "tra-sen", 2);   // 360.000, 140.000 left
        await visitor.SetQuantityAsync("/builder/quantity", "mut-gung", 1);  // 90.000, 50.000 left

        var html = await visitor.PageAsync(StepTwo);
        // "+ Thêm" is greyed out and the card says by how much (2026-12-20 mockup: the reason under the card).
        Assert.Equal("Vượt ngân sách 100.000đ", Reason(html, "hat-dieu-rang-muoi"));   // 150.000 - 50.000
        Assert.Contains("class=\"qty-add\" disabled", Card(html, "hat-dieu-rang-muoi"));
        Assert.Equal("Vượt ngân sách 5.000đ", Reason(html, "keo-dua"));                // 55.000 - 50.000
        Assert.Contains("value=\"3\" aria-label=\"Thêm một Trà sen\" data-qty-step=\"plus\" disabled", Card(html, "tra-sen"));
        Assert.Equal("", Reason(html, "muoi-tom-tay-ninh"));                              // 50.000: exactly what is left
        Assert.Contains("data-qty-step=\"add\"", Card(html, "muoi-tom-tay-ninh"));

        // A button the page showed as off changes nothing when sent anyway.
        await visitor.SetQuantityAsync("/builder/quantity", "hat-dieu-rang-muoi", 1);
        await visitor.SetQuantityAsync("/builder/quantity", "tra-sen", 3);
        Assert.Equal(new Dictionary<string, int> { ["tra-sen"] = 2, ["mut-gung"] = 1 }, await LinesAsync(visitor));

        await visitor.SetQuantityAsync("/builder/quantity", "muoi-tom-tay-ninh", 1);
        Assert.Equal("0đ", Left(await visitor.PageAsync(StepTwo)));
    }

    [Fact]
    public async Task The_stock_is_a_cap_too()
    {
        var visitor = await VisitorAsync();
        await visitor.SetQuantityAsync("/builder/quantity", "keo-dua", 5);   // the whole stock; a jump to the amount is checked on the last one added

        var html = await visitor.PageAsync(StepTwo);
        Assert.Contains("value=\"6\" aria-label=\"Thêm một Kẹo dừa\" data-qty-step=\"plus\" disabled", Card(html, "keo-dua"));

        await visitor.SetQuantityAsync("/builder/quantity", "keo-dua", 6);
        Assert.Equal(5, (await LinesAsync(visitor))["keo-dua"]);
    }

    [Fact]
    public async Task An_item_out_of_date_for_the_delivery_date_cannot_go_in()
    {
        var visitor = await VisitorAsync();

        await visitor.SetQuantityAsync("/builder/quantity", "banh-quy-bo", 1);   // expires 10/01/2027, before 15/01 + 7 days

        Assert.Empty(await LinesAsync(visitor));
        var html = await visitor.PageAsync(StepTwo + "?inDate=false");
        Assert.Equal("Hết hạn trước ngày giao", Reason(html, "banh-quy-bo"));
        Assert.Contains("class=\"qty-add\" disabled", Card(html, "banh-quy-bo"));
    }

    [Fact]
    public async Task A_line_that_went_out_of_date_after_the_date_changed_is_flagged_in_the_panel()
    {
        var visitor = await VisitorAsync();
        await visitor.SetQuantityAsync("/builder/quantity", "mut-gung", 1);   // expires 31/03/2027
        await fixture.WithDbAsync(db => db.Hampers.Where(h => h.Token == visitor.HamperToken)
            .ExecuteUpdateAsync(s => s.SetProperty(h => h.DeliveryDate, new DateOnly(2027, 3, 28))));

        var panel = Panel(await visitor.PageAsync(StepTwo));

        Assert.Contains("<span class=\"is-late\">HSD 31/03/2027, trước ngày giao</span>", panel);
        Assert.Contains("<p class=\"box-total__late\">Mứt gừng hết hạn trước ngày giao. Bạn bỏ món này hoặc chọn ngày giao sớm hơn nhé.</p>", panel);
    }

    [Fact]
    public async Task After_the_budget_is_lowered_the_box_shows_how_far_over_and_items_can_still_come_out()
    {
        var visitor = await VisitorAsync();
        await visitor.SetQuantityAsync("/builder/quantity", "tra-sen", 2);   // 360.000
        await fixture.WithDbAsync(db => db.Hampers.Where(h => h.Token == visitor.HamperToken)
            .ExecuteUpdateAsync(s => s.SetProperty(h => h.BudgetVnd, 300_000L)));

        var html = await visitor.PageAsync(StepTwo);
        Assert.Equal("60.000đ", Over(html));
        Assert.Contains("Trong hộp: 2 món, vượt 60.000đ", html);   // the phone bar

        await visitor.SetQuantityAsync("/builder/quantity", "tra-sen", 1);
        Assert.Equal(1, (await LinesAsync(visitor))["tra-sen"]);
    }

    [Fact]
    public async Task Made_up_requests_change_nothing_or_are_refused()
    {
        var visitor = await VisitorAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await visitor.SetQuantityAsync("/builder/quantity", "khong-co", 1)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await visitor.SetQuantityAsync("/builder/quantity", "tra-sen", 1, withToken: false)).StatusCode);   // anti-forgery
        await visitor.SetQuantityAsync("/builder/quantity", "tra-sen", 9);   // 9 x 180.000 is over the budget
        Assert.Empty(await LinesAsync(visitor));

        await visitor.SetQuantityAsync("/builder/quantity", "tra-sen", 1);
        await visitor.SetQuantityAsync("/builder/quantity", "tra-sen", -5);   // below 0 takes it out, nothing worse
        Assert.Empty(await LinesAsync(visitor));
    }

    [Fact]
    public async Task Without_a_hamper_or_with_the_items_locked_nothing_is_saved()
    {
        var locked = await VisitorAsync();
        await locked.PageAsync(StepTwo);   // the page's form token, read while the items are open (locked, the page sends to step 1)
        await fixture.WithDbAsync(db => db.Hampers.Where(h => h.Token == locked.HamperToken)
            .ExecuteUpdateAsync(s => s.SetProperty(h => h.DeliveryDate, (DateOnly?)null)));

        var response = await locked.SetQuantityAsync("/builder/quantity", "tra-sen", 1);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Empty(await LinesAsync(locked));

        var stranger = new Visitor(fixture.Client(), "not-a-token");
        await stranger.PageAsync("/builder");
        Assert.Equal(HttpStatusCode.Redirect, (await stranger.SetQuantityAsync("/builder/quantity", "tra-sen", 1)).StatusCode);
    }

    [Fact]
    public async Task The_redirect_keeps_the_list_filters_and_the_forms_post_with_them()
    {
        var visitor = await VisitorAsync();
        var html = await visitor.PageAsync(StepTwo + "?category=banh&q=gung&sort=price-asc&inDate=false");

        Assert.Contains("action=\"/builder/quantity?category=banh&q=gung&sort=price-asc&inDate=false\"", html);

        var response = await visitor.SetQuantityAsync("/builder/quantity?category=banh&q=gung&sort=price-asc&inDate=false", "banh-gung", 1);
        Assert.Equal("/builder/chon-mon?category=banh&q=gung&sort=price-asc&inDate=false#mon-banh-gung", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Deleting_a_hamper_deletes_its_lines_and_an_item_in_a_hamper_cannot_be_deleted()
    {
        var visitor = await VisitorAsync();
        await visitor.SetQuantityAsync("/builder/quantity", "tra-sen", 1);

        await Assert.ThrowsAsync<DbUpdateException>(() => fixture.WithDbAsync(async db =>
        {
            db.Products.Remove(await db.Products.SingleAsync(p => p.Slug == "tra-sen"));
            return await db.SaveChangesAsync();
        }));

        await fixture.WithDbAsync(db => db.Hampers.Where(h => h.Token == visitor.HamperToken).ExecuteDeleteAsync());
        Assert.Empty(await LinesAsync(visitor));
    }

    [Fact]
    public async Task The_page_is_well_formed_with_items_in_the_box_and_over_budget()
    {
        var visitor = await VisitorAsync();
        await visitor.SetQuantityAsync("/builder/quantity", "tra-sen", 2);
        await visitor.SetQuantityAsync("/builder/quantity", "mut-gung", 1);
        BuilderItemsTests.AssertWellFormed("items in the box", await RawAsync(visitor));

        await fixture.WithDbAsync(db => db.Hampers.Where(h => h.Token == visitor.HamperToken)
            .ExecuteUpdateAsync(s => s.SetProperty(h => h.BudgetVnd, 100_000L)));
        BuilderItemsTests.AssertWellFormed("over budget", await RawAsync(visitor));
    }

    // AssertWellFormed reads ids, labels and file paths, which decoding does not change.
    private static Task<string> RawAsync(Visitor visitor) => visitor.PageAsync(StepTwo);
}
