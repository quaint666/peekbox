using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Peekbox.Web.Data;
using Peekbox.Web.Services;

namespace Peekbox.Tests;

// Step 3, the review page (F34 to F36). Budget 500.000đ, delivery 15/01/2027. Amounts are written out on purpose: a test
// that worked them out with Pricing would agree with a mistake in it. Seed: Trà sen 180.000 (expires 31/12/2027), Hạt
// điều rang muối 150.000, Mứt gừng 90.000 (expires 31/03/2027), Mứt dừa 70.000 (expires 28/02/2027). Packaging: kraft 0,
// hard box with bow 40.000, rattan basket 70.000. A delivery on 28/03/2027 makes the two "Mứt" late.
[Collection(DatabaseCollection.Name)]
public class ReviewPageTests(PeekboxFixture fixture)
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

    private Task ChangeHamperAsync(Visitor visitor, Action<Hamper> change) =>
        fixture.WithDbAsync(async db =>
        {
            var hamper = await db.Hampers.SingleAsync(h => h.Token == visitor.HamperToken);
            change(hamper);
            return await db.SaveChangesAsync();
        });

    private Task DeliverLateAsync(Visitor visitor) => ChangeHamperAsync(visitor, h => h.DeliveryDate = new DateOnly(2027, 3, 28));

    private static string Text(string html) => WebUtility.HtmlDecode(Regex.Replace(html, @"\s+", " "));

    private static string Slip(string html) => Regex.Match(html, @"<aside class=""rv-side""[\s\S]*?</aside>").Value;

    private static string Line(string html, string slug) => Regex.Match(html, $@"<li class=""rv-line"" id=""mon-{slug}"">[\s\S]*?</li>").Value;

    private static string Bar(string html) => Regex.Match(html, @"<div class=""rv-bar"" data-bottom-bar[\s\S]*?</div>").Value;

    private async Task<string> ReviewAsync(Visitor visitor) => Text(await visitor.PageAsync("/builder/review"));

    private const string Cart = "<form class=\"rv-buy-form\" method=\"post\" action=\"/cart/add\">";

    private const string CartOff = "<button type=\"button\" class=\"btn btn--primary rv-buy\" disabled aria-describedby=\"het-han\">Thêm vào giỏ hàng</button>";

    [Fact]
    public async Task An_open_hamper_with_an_empty_box_shows_the_empty_review()
    {
        var html = await ReviewAsync(await VisitorAsync());

        Assert.Contains(">Hộp quà đang trống</h2>", html);
        Assert.Contains("<p>Bạn có <strong>500.000đ</strong> để chọn món.</p>", html);
        Assert.Contains("href=\"/builder/chon-mon\">Chọn món cho hộp quà</a>", html);
        Assert.Matches("href=\"/dip/[a-z0-9-]+\">Hoặc chọn một hộp có sẵn</a>", html);
        Assert.DoesNotContain("Thêm vào giỏ hàng", html);
        Assert.DoesNotContain("rv-side", html);
        Assert.DoesNotContain("data-bottom-bar", html);
    }

    [Fact]
    public async Task No_hamper_no_date_or_a_passed_date_goes_to_step_1()
    {
        var none = new Visitor(fixture.Client(), null);
        Assert.Equal("/builder", (await none.GetAsync("/builder/review")).Headers.Location?.OriginalString);

        var visitor = await VisitorAsync(("tra-sen", 1));
        await ChangeHamperAsync(visitor, h => h.DeliveryDate = null);
        Assert.Equal("/builder", (await visitor.GetAsync("/builder/review")).Headers.Location?.OriginalString);
        await ChangeHamperAsync(visitor, h => h.DeliveryDate = new DateOnly(2000, 1, 1));
        Assert.Equal("/builder", (await visitor.GetAsync("/builder/review")).Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Step_2_has_its_tick_only_while_the_box_holds_an_item()
    {
        var full = await ReviewAsync(await VisitorAsync(("tra-sen", 1)));
        Assert.Contains("<li class=\"steps__step is-done\"><a href=\"/builder/chon-mon\" aria-label=\"Chọn món, đã xong\">", full);

        var empty = await ReviewAsync(await VisitorAsync());
        Assert.Contains("<li class=\"steps__step is-done\"><a href=\"/builder\" aria-label=\"Ngân sách, đã xong\">", empty);
        Assert.Contains("<li class=\"steps__step\"><a href=\"/builder/chon-mon\" aria-label=\"Chọn món, chưa xong\"><i aria-hidden=\"true\">2</i>", empty);
    }

    [Fact]
    public async Task The_full_review_shows_the_three_cards_and_the_total()
    {
        var html = await ReviewAsync(await VisitorAsync(("tra-sen", 1), ("hat-dieu-rang-muoi", 1), ("mut-gung", 1)));

        Assert.Contains("<title>Xem lại hộp quà · Peekbox</title>", html);
        Assert.Contains("<dt>Ngân sách</dt><dd>500.000đ</dd>", html);
        Assert.Contains("<dt>Ngày giao</dt><dd>Thứ Sáu 15/01/2027</dd>", html);
        Assert.Contains("href=\"/builder\" aria-label=\"Đổi ngân sách hoặc ngày giao\">Đổi</a>", html);
        Assert.Contains("value=\"kraft\" aria-pressed=\"true\">", html);
        Assert.Contains("value=\"hard-bow\" aria-pressed=\"false\">", html);
        Assert.Contains("value=\"rattan\" aria-pressed=\"false\">", html);   // 420.000 + 70.000 fits
        Assert.Contains("<p class=\"meta\">Trà Hiên Xưa, 100 g, Hà Nội</p>", Line(html, "tra-sen"));
        Assert.Contains("<p class=\"meta\">HSD 12/2027</p>", Line(html, "tra-sen"));
        Assert.DoesNotContain("một món", html);
        Assert.Contains("href=\"/builder/chon-mon#chon-mon\">Quay lại đổi món</a>", html);

        var slip = Slip(html);
        Assert.Contains("<span>3 món</span><span>420.000đ</span>", slip);
        Assert.Contains("<span>Hộp giấy kraft</span><span>Miễn phí</span>", slip);
        Assert.Contains("Còn <strong>80.000đ</strong> để chọn thêm món", slip);
        Assert.Contains("<span>Tổng tiền cả hộp</span><span>420.000đ</span>", slip);
        Assert.Contains(">Đã gồm thuế</p>", slip);
        Assert.Contains("Phí giao hàng được tính ở bước thanh toán, tùy phường và ngày giao bạn chọn.", slip);
        Assert.Contains(Cart, slip);
        Assert.DoesNotContain("disabled", slip);
    }

    [Fact]
    public async Task A_line_of_two_shows_the_price_of_one_and_its_line_total()
    {
        var line = Line(await ReviewAsync(await VisitorAsync(("mut-gung", 2))), "mut-gung");

        Assert.Contains("<p class=\"meta\">90.000đ một món</p>", line);
        Assert.Contains("<span class=\"rv-line__price\">180.000đ</span>", line);
    }

    [Fact]
    public async Task Minus_at_one_and_the_bin_open_the_same_question_and_its_yes_posts_zero()
    {
        var line = Line(await ReviewAsync(await VisitorAsync(("tra-sen", 1))), "tra-sen");

        Assert.Contains("<button type=\"button\" class=\"rv-qty__btn\" popovertarget=\"bo-tra-sen\" aria-label=\"Bỏ Trà sen\">−</button>", line);
        Assert.Contains("<button type=\"button\" class=\"rv-del\" popovertarget=\"bo-tra-sen\" aria-label=\"Bỏ Trà sen\">", line);
        Assert.Contains("id=\"bo-tra-sen\" popover role=\"dialog\"", line);
        Assert.Contains(">Bỏ Trà sen khỏi hộp?</h2>", line);
        Assert.Contains("<input type=\"hidden\" name=\"slug\" value=\"tra-sen\"> <button type=\"submit\" class=\"btn btn--danger\" name=\"quantity\" value=\"0\">Bỏ món</button>", line);
        Assert.Contains("action=\"/builder/quantity?from=review\"", line);
        Assert.Contains("popovertargetaction=\"hide\" autofocus>Giữ lại</button>", line);
    }

    [Fact]
    public async Task Plus_is_off_when_one_more_does_not_fit_or_the_item_is_late()
    {
        var visitor = await VisitorAsync(("tra-sen", 2), ("mut-gung", 1));   // 450.000 of 500.000

        Assert.Contains("value=\"3\" aria-label=\"Thêm Trà sen\" disabled=\"disabled\">+</button>", Line(await ReviewAsync(visitor), "tra-sen"));

        var roomy = await VisitorAsync(("mut-gung", 1));
        Assert.Contains("value=\"2\" aria-label=\"Thêm Mứt gừng\">+</button>", Line(await ReviewAsync(roomy), "mut-gung"));
        await DeliverLateAsync(roomy);
        Assert.Contains("value=\"2\" aria-label=\"Thêm Mứt gừng\" disabled=\"disabled\">+</button>", Line(await ReviewAsync(roomy), "mut-gung"));
    }

    [Fact]
    public async Task A_late_item_shows_the_alert_and_the_red_expiry_and_turns_the_cart_buttons_off()
    {
        var visitor = await VisitorAsync(("tra-sen", 1), ("mut-gung", 1));
        await DeliverLateAsync(visitor);

        var html = await ReviewAsync(visitor);

        Assert.Contains("id=\"het-han\" role=\"alert\"> <p>Mứt gừng hết hạn trước ngày giao. Bạn bỏ món này hoặc chọn ngày giao sớm hơn nhé.</p>", html);
        Assert.Contains("action=\"/builder/review/bo-mon-het-han\"", html);
        Assert.Contains(">Bỏ món hết hạn</button>", html);
        Assert.Contains("href=\"/builder\">Đổi ngày giao</a>", html);
        Assert.Contains("<p class=\"meta is-late\">HSD 31/03/2027, hết hạn trước ngày giao</p>", Line(html, "mut-gung"));
        Assert.DoesNotContain("is-late", Line(html, "tra-sen"));
        Assert.Contains(CartOff, Slip(html));
        Assert.Contains(CartOff, Bar(html));
        Assert.DoesNotContain("/cart/add", html);
    }

    [Fact]
    public async Task Over_budget_shows_the_red_line_and_keeps_the_cart_button()
    {
        var visitor = await VisitorAsync(("tra-sen", 1), ("hat-dieu-rang-muoi", 1), ("mut-gung", 1));
        await ChangeHamperAsync(visitor, h => h.BudgetVnd = 300_000);

        var slip = Slip(await ReviewAsync(visitor));

        Assert.Contains("<p class=\"rv-left rv-left--over\">Vượt ngân sách 120.000đ</p>", slip);
        Assert.Contains("class=\"box-meter is-over\"", slip);
        Assert.Contains(Cart, slip);
    }

    [Fact]
    public async Task A_packaging_that_is_too_dear_is_off_and_says_how_far_over()
    {
        var html = await ReviewAsync(await VisitorAsync(("tra-sen", 2), ("mut-gung", 1)));   // 450.000; the basket is 70.000

        Assert.Contains("value=\"rattan\" aria-pressed=\"false\" disabled=\"disabled\">", html);
        Assert.Contains("<p class=\"packaging-option__over\">Giỏ mây vượt ngân sách 20.000đ</p>", html);
        Assert.DoesNotContain("Hộp cứng có nơ vượt", html);
    }

    [Fact]
    public async Task The_phone_bar_shows_the_total_and_the_same_button()
    {
        var bar = Bar(await ReviewAsync(await VisitorAsync(("tra-sen", 1))));

        Assert.Contains("aria-label=\"Tổng tiền hộp quà\"", bar);
        Assert.Contains("Tổng tiền<strong>180.000đ</strong>", bar);
    }

    [Fact]
    public async Task A_tile_saves_the_packaging_and_comes_back_to_the_packaging_card()
    {
        var visitor = await VisitorAsync(("tra-sen", 1));

        var response = await visitor.PostAsync("/builder/packaging", new() { ["packaging"] = "rattan", ["next"] = "review" });

        Assert.Equal("/builder/review", response.Headers.Location?.OriginalString);
        Assert.Equal("rattan", await PackagingOfAsync(visitor));
    }

    [Fact]
    public async Task A_packaging_too_dear_sent_from_review_comes_back_to_review()
    {
        var visitor = await VisitorAsync(("tra-sen", 2), ("mut-gung", 1));

        var fromReview = await visitor.PostAsync("/builder/packaging", new() { ["packaging"] = "rattan", ["next"] = "review" });
        var fromStep2 = await visitor.PostAsync("/builder/packaging", new() { ["packaging"] = "rattan" });

        Assert.Equal("/builder/review#cach-goi", fromReview.Headers.Location?.OriginalString);
        Assert.Equal("/builder/chon-mon#dong-goi", fromStep2.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task A_change_on_the_review_page_comes_back_at_that_line_or_at_the_list()
    {
        var visitor = await VisitorAsync(("tra-sen", 1), ("mut-gung", 1));

        var more = await visitor.PostAsync("/builder/quantity?from=review", new() { ["slug"] = "tra-sen", ["quantity"] = "2" });
        var gone = await visitor.PostAsync("/builder/quantity?from=review", new() { ["slug"] = "mut-gung", ["quantity"] = "0" });

        Assert.Equal("/builder/review#mon-tra-sen", more.Headers.Location?.OriginalString);
        Assert.Equal("/builder/review#cac-mon", gone.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Removing_the_last_item_on_the_review_page_shows_the_empty_review()
    {
        var visitor = await VisitorAsync(("mut-gung", 1));

        await visitor.PostAsync("/builder/quantity?from=review", new() { ["slug"] = "mut-gung", ["quantity"] = "0" });

        Assert.Contains("Hộp quà đang trống", await ReviewAsync(visitor));
    }

    [Fact]
    public async Task Dropping_the_late_items_removes_every_one_and_keeps_the_rest()
    {
        var visitor = await VisitorAsync(("tra-sen", 1), ("mut-gung", 1), ("mut-dua", 1));
        await DeliverLateAsync(visitor);

        var response = await visitor.PostAsync("/builder/review/bo-mon-het-han", []);

        Assert.Equal("/builder/review", response.Headers.Location?.OriginalString);
        var html = await ReviewAsync(visitor);
        Assert.NotEmpty(Line(html, "tra-sen"));
        Assert.Empty(Line(html, "mut-gung"));
        Assert.Empty(Line(html, "mut-dua"));
        Assert.DoesNotContain("het-han\"", html);
    }

    [Fact]
    public async Task Dropping_with_nothing_late_changes_nothing()
    {
        var visitor = await VisitorAsync(("tra-sen", 1), ("mut-gung", 2));
        await visitor.PostAsync("/builder/packaging", new() { ["packaging"] = "hard-bow" });

        await visitor.PostAsync("/builder/review/bo-mon-het-han", []);

        var html = await ReviewAsync(visitor);
        Assert.Contains("<span>3 món</span><span>360.000đ</span>", Slip(html));
        Assert.Equal("hard-bow", await PackagingOfAsync(visitor));
    }

    [Fact]
    public async Task Dropping_the_late_items_that_empties_the_box_clears_the_packaging()
    {
        var visitor = await VisitorAsync(("mut-gung", 1), ("mut-dua", 1));
        await visitor.PostAsync("/builder/packaging", new() { ["packaging"] = "rattan" });
        await DeliverLateAsync(visitor);

        await visitor.PostAsync("/builder/review/bo-mon-het-han", []);

        Assert.Null(await PackagingOfAsync(visitor));
        Assert.Contains("Hộp quà đang trống", await ReviewAsync(visitor));
    }

    [Fact]
    public async Task Dropping_the_late_items_is_a_post_with_a_token_and_needs_a_hamper()
    {
        var visitor = await VisitorAsync(("mut-gung", 1));
        await DeliverLateAsync(visitor);

        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await visitor.GetAsync("/builder/review/bo-mon-het-han")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await visitor.PostAsync("/builder/review/bo-mon-het-han", [], withToken: false)).StatusCode);
        Assert.NotEmpty(Line(await ReviewAsync(visitor), "mut-gung"));

        var none = new Visitor(fixture.Client(), null);
        await none.PageAsync("/builder");   // a token from a page a visitor without a hamper can open
        Assert.Equal("/builder", (await none.PostAsync("/builder/review/bo-mon-het-han", [])).Headers.Location?.OriginalString);
    }
}
