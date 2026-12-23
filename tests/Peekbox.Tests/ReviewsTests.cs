using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Peekbox.Web.Data;
using Peekbox.Web.Security.Admin;
using Peekbox.Web.Services;

using static Peekbox.Tests.AdminOrdersKit;

namespace Peekbox.Tests;

// Reviews (F30, wave 4b): a customer with a DELIVERED order that holds the item writes one (order number and the sender's phone), once per item
// per order; it shows on the item page and the home page only after a Manager approves it; a hidden one goes away again. Every test removes the
// reviews it made, because the home page strip shows the latest of any item.
[Collection(DatabaseCollection.Name)]
public class ReviewsTests(PeekboxFixture fixture) : IAsyncLifetime
{
    private const string Slug = "tra-sen";

    public async ValueTask InitializeAsync() => await fixture.WithDbAsync(db => db.Reviews.ExecuteDeleteAsync());

    public async ValueTask DisposeAsync() => await fixture.WithDbAsync(db => db.Reviews.ExecuteDeleteAsync());

    private async Task<Visitor> ManagerAsync(string role = AdminRoles.Manager) =>
        await AdminTestKit.SignedInAsync(fixture, await AdminTestKit.CreateUserAsync(fixture, role));

    private static Dictionary<string, string> Form(int orderId, string phone = "0900000000", string rating = "5", string name = "Lan A.", string text = "Trà thơm, đóng gói đẹp.") => new()
    {
        ["number"] = OrderNumberOf(orderId), ["phone"] = phone, ["rating"] = rating, ["name"] = name, ["text"] = text,
    };

    private static string OrderNumberOf(int id) => $"PEEK{id:D6}";

    private async Task<HttpResponseMessage> SubmitAsync(Visitor visitor, Dictionary<string, string> form, string slug = Slug)
    {
        await visitor.PageAsync($"/items/{slug}");
        return await visitor.PostAsync($"/items/{slug}/review", form);
    }

    private Task<List<Review>> AllAsync() => fixture.WithDbAsync(db => db.Reviews.AsNoTracking().OrderBy(r => r.Id).ToListAsync());

    private async Task<int> DeliveredOrderAsync(OrderStatus status = OrderStatus.Delivered) => await OrderAsync(fixture, AdminOrdersKit.Day(), status: status);

    // ---- writing ----

    [Fact]
    public async Task A_delivered_order_with_the_item_and_its_phone_makes_a_pending_review_that_is_not_shown_yet()
    {
        var id = await DeliveredOrderAsync();
        var visitor = new Visitor(fixture.Client());

        var response = await SubmitAsync(visitor, Form(id, phone: "0900 000 000"));   // spaces in the phone are fine, as on the track page

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal($"/items/{Slug}#danh-gia", response.Headers.Location?.OriginalString);
        var review = Assert.Single(await AllAsync());
        Assert.Equal((ReviewStatus.Pending, 5, "Lan A.", id), (review.Status, review.Rating, review.AuthorName, review.OrderId));
        var page = await visitor.PageAsync($"/items/{Slug}");
        Assert.Contains("Cảm ơn bạn. Đánh giá sẽ hiện trên trang sau khi cửa hàng duyệt.", page);
        Assert.DoesNotContain("Trà thơm, đóng gói đẹp.", page);
        Assert.Contains("Chưa có đánh giá nào.", page);
        Assert.DoesNotMatch(@"<details[^>]* open", page);   // the form is closed again after a good post
        Assert.DoesNotContain("Cảm ơn bạn. Đánh giá", await visitor.PageAsync($"/items/{Slug}"));   // shown once
    }

    [Theory]
    [InlineData("wrong-phone")]
    [InlineData("wrong-number")]
    [InlineData("not-delivered")]
    [InlineData("item-not-in-order")]
    [InlineData("unknown-number")]
    public async Task Any_mismatch_gets_the_same_message_and_makes_nothing(string what)
    {
        var id = await DeliveredOrderAsync(what == "not-delivered" ? OrderStatus.Delivering : OrderStatus.Delivered);
        var other = await DeliveredOrderAsync();
        var form = what switch
        {
            "wrong-phone" => Form(id, phone: "0911222333"),
            "wrong-number" => Form(other + 1_000),
            "unknown-number" => new Dictionary<string, string> { ["number"] = "abc", ["phone"] = "0900000000", ["rating"] = "5", ["name"] = "X", ["text"] = "Y" },
            _ => Form(id),
        };
        var slug = what == "item-not-in-order" ? "tra-gung" : Slug;
        var visitor = new Visitor(fixture.Client());

        var response = await SubmitAsync(visitor, form, await SlugExistsAsync(slug) ? slug : (await AnotherSlugAsync()));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Không tìm thấy đơn đã giao nào khớp", await visitor.TextAsync(response));
        Assert.Empty(await AllAsync());
    }

    private Task<bool> SlugExistsAsync(string slug) => fixture.WithDbAsync(db => db.Products.AnyAsync(p => p.Slug == slug));

    // An item that exists and that the test order does not hold.
    private Task<string> AnotherSlugAsync() => fixture.WithDbAsync(db => db.Products.Where(p => p.Slug != Slug).OrderBy(p => p.Id).Select(p => p.Slug).FirstAsync());

    [Fact]
    public async Task An_unknown_item_is_a_404_for_the_page_and_for_a_review()
    {
        var visitor = new Visitor(fixture.Client());
        await visitor.PageAsync($"/items/{Slug}");

        Assert.Equal(HttpStatusCode.NotFound, (await visitor.PostAsync("/items/no-such-item/review", Form(1))).StatusCode);
    }

    [Fact]
    public async Task A_second_review_of_the_same_item_for_the_same_order_is_refused_and_eight_at_once_make_one()
    {
        var id = await DeliveredOrderAsync();
        var visitor = new Visitor(fixture.Client());
        await SubmitAsync(visitor, Form(id));

        var again = await SubmitAsync(visitor, Form(id, name: "Người khác"));

        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Contains("đã có đánh giá cho món này rồi", await visitor.TextAsync(again));

        var second = await DeliveredOrderAsync();
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            using var scope = fixture.Factory.Services.CreateScope();
            return (await scope.ServiceProvider.GetRequiredService<Reviews>().SubmitAsync(Slug, new ReviewForm(OrderNumberOf(second), "0900000000", "4", "Song song", "Nội dung"))).Outcome;
        }));
        Assert.Equal(1, results.Count(r => r == ReviewSubmit.Created));
        Assert.Equal(7, results.Count(r => r == ReviewSubmit.Already));
        Assert.Equal(1, await fixture.WithDbAsync(db => db.Reviews.CountAsync(r => r.OrderId == second)));
    }

    [Theory]
    [InlineData("rating", "0")]
    [InlineData("rating", "6")]
    [InlineData("rating", "x")]
    [InlineData("rating", "")]
    [InlineData("name", "   ")]
    [InlineData("text", "")]
    public async Task A_bad_box_gives_the_page_back_with_the_problem_and_what_was_typed_and_makes_nothing(string box, string value)
    {
        var id = await DeliveredOrderAsync();
        var visitor = new Visitor(fixture.Client());
        var form = Form(id, text: "Nội dung đã gõ dở");
        form[box] = value;

        var response = await SubmitAsync(visitor, form);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await visitor.TextAsync(response);
        Assert.Contains(OrderNumberOf(id), page);
        if (box != "text")
        {
            Assert.Contains("Nội dung đã gõ dở", page);
        }

        Assert.Empty(await AllAsync());
    }

    [Fact]
    public async Task A_name_or_a_text_that_is_too_long_is_refused()
    {
        var id = await DeliveredOrderAsync();
        var visitor = new Visitor(fixture.Client());

        Assert.Contains("tối đa 60", await visitor.TextAsync(await SubmitAsync(visitor, Form(id, name: new string('x', 61)))));
        Assert.Contains("tối đa 1000", await visitor.TextAsync(await SubmitAsync(visitor, Form(id, text: new string('x', 1001)))));
        Assert.Empty(await AllAsync());
    }

    [Fact]
    public async Task After_the_limit_of_tries_the_form_answers_429_with_a_message()
    {
        await using var limited = fixture.Factory.WithWebHostBuilder(b => b.UseSetting("RateLimits:TrackPer15Minutes", "1"));
        var visitor = new Visitor(fixture.Client(limited));
        await visitor.PageAsync($"/items/{Slug}");
        var id = await DeliveredOrderAsync();

        var first = await visitor.PostAsync($"/items/{Slug}/review", Form(id, phone: "0911222333"));
        var second = await visitor.PostAsync($"/items/{Slug}/review", Form(id));

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
        Assert.Contains("Bạn đã thử quá nhiều lần", await visitor.TextAsync(second));
        Assert.Empty(await AllAsync());
    }

    // ---- reading ----

    private async Task<int> ReviewAsync(ReviewStatus status, int rating = 5, string name = "Khách", string text = "Nội dung")
    {
        var id = await DeliveredOrderAsync();
        return await fixture.WithDbAsync(async db =>
        {
            var productId = await db.Products.Where(p => p.Slug == Slug).Select(p => p.Id).SingleAsync();
            var review = new Review { ProductId = productId, OrderId = id, Rating = rating, AuthorName = name, Text = text, Status = status, CreatedAt = TestClock.Instance.GetUtcNow() };
            db.Reviews.Add(review);
            await db.SaveChangesAsync();
            return review.Id;
        });
    }

    [Fact]
    public async Task The_rating_under_the_name_and_the_bars_in_the_box_say_the_same_numbers()
    {
        var none = System.Net.WebUtility.HtmlDecode(await new Visitor(fixture.Client()).PageAsync($"/items/{Slug}"));
        Assert.Contains("<a class=\"item-rating__link item-rating__link--none\" href=\"#danh-gia\">Chưa có đánh giá</a>", none);
        Assert.DoesNotContain("reviews__bars", none);

        await ReviewAsync(ReviewStatus.Approved, 5);
        await ReviewAsync(ReviewStatus.Approved, 5);
        await ReviewAsync(ReviewStatus.Approved, 4);
        await ReviewAsync(ReviewStatus.Pending, 1);   // not counted anywhere

        var page = System.Net.WebUtility.HtmlDecode(await new Visitor(fixture.Client()).PageAsync($"/items/{Slug}"));

        Assert.Contains("href=\"#danh-gia\" aria-label=\"4.7 trên 5 sao, 3 đánh giá. Xem đánh giá\"><span class=\"item-rating__star\" aria-hidden=\"true\">★</span> <strong>4.7</strong> <span>(3 đánh giá)</span></a>", page);
        var bars = System.Text.RegularExpressions.Regex.Matches(page, @"<meter class=""reviews__bar"" min=""0"" max=""(\d+)"" value=""(\d+)"" aria-label=""(\d) sao: (\d+) đánh giá""")
            .Select(m => (Max: m.Groups[1].Value, Value: m.Groups[2].Value, Star: m.Groups[3].Value)).ToList();
        Assert.Equal([("3", "2", "5"), ("3", "1", "4"), ("3", "0", "3"), ("3", "0", "2"), ("3", "0", "1")], bars);   // five rows, five stars at the top
    }

    // The summary draws the average as five stars filled in steps of 5 % (4.67 of 5 is 93 %, the nearer step is 95), and each review
    // draws its own whole number of stars (4 of 5 is 80 %). The words stay for a screen reader; the stars are decoration.
    [Fact]
    public async Task The_summary_and_each_review_draw_their_stars_and_say_the_rating_in_words()
    {
        await ReviewAsync(ReviewStatus.Approved, 5);
        await ReviewAsync(ReviewStatus.Approved, 5);
        await ReviewAsync(ReviewStatus.Approved, 4, "Bốn Sao", "Khá tốt");

        var page = System.Text.RegularExpressions.Regex.Replace(System.Net.WebUtility.HtmlDecode(await new Visitor(fixture.Client()).PageAsync($"/items/{Slug}")), @">\s+<", "><");

        Assert.Contains("<strong class=\"reviews__avg\">4.7</strong><span class=\"visually-hidden\"> trên 5 sao</span><span class=\"stars stars--p95\" aria-hidden=\"true\"></span><span class=\"meta\">(3 đánh giá)</span>", page);
        Assert.Contains("<strong>Bốn Sao</strong><span class=\"stars stars--p80\" aria-hidden=\"true\"></span><span class=\"visually-hidden\">4 trên 5 sao</span>", page);
        Assert.DoesNotContain("☆", page);
    }

    [Fact]
    public async Task The_star_picture_and_every_fill_step_the_page_can_ask_for_exist()
    {
        var svg = await fixture.Client().GetAsync("/images/star.svg", TestContext.Current.CancellationToken);
        Assert.Equal(System.Net.HttpStatusCode.OK, svg.StatusCode);
        Assert.Equal("image/svg+xml", svg.Content.Headers.ContentType!.MediaType);

        var css = await fixture.Client().GetStringAsync("/css/item.css", TestContext.Current.CancellationToken);
        Assert.Contains("url('/images/star.svg')", css);
        for (var percent = 0; percent <= 100; percent += 5)
        {
            Assert.Contains($".stars--p{percent} {{ --fill: {percent}%; }}", css);
        }
    }

    [Fact]
    public async Task The_price_bar_is_not_switched_off_on_a_wide_screen()
    {
        var css = await fixture.Client().GetStringAsync("/css/item.css", TestContext.Current.CancellationToken);

        Assert.DoesNotContain(".item-bar { display: none; }", css);
        Assert.Contains(".item-bar { flex-direction: row;", css);
    }

    [Fact]
    public async Task Only_approved_reviews_show_with_their_average_and_count_newest_first_and_at_most_ten()
    {
        await ReviewAsync(ReviewStatus.Approved, 5, "Năm Sao", "Rất tốt");
        await ReviewAsync(ReviewStatus.Approved, 4, "Bốn Sao", "Khá tốt");
        await ReviewAsync(ReviewStatus.Pending, 1, "Chờ Duyệt", "Chưa hiện");
        await ReviewAsync(ReviewStatus.Hidden, 1, "Đã Ẩn", "Đã ẩn đi");

        var page = await new Visitor(fixture.Client()).PageAsync($"/items/{Slug}");

        Assert.Contains("reviews__avg\">4.5</strong>", page);
        Assert.Contains("(2 đánh giá)", page);
        Assert.Contains("Rất tốt", page);
        Assert.Contains("Khá tốt", page);
        Assert.DoesNotContain("Chưa hiện", page);
        Assert.DoesNotContain("Đã ẩn đi", page);
        Assert.True(page.IndexOf("Bốn Sao", StringComparison.Ordinal) < page.IndexOf("Năm Sao", StringComparison.Ordinal));   // the later one first

        for (var n = 0; n < 12; n++)
        {
            await ReviewAsync(ReviewStatus.Approved, 3, $"Số {n:D2}", $"Dòng đánh giá số {n:D2}");
        }

        var many = await new Visitor(fixture.Client()).PageAsync($"/items/{Slug}");
        Assert.Equal(Reviews.PerPage, Regex.Matches(many, "Dòng đánh giá số ").Count + Regex.Matches(many, "Rất tốt").Count + Regex.Matches(many, "Khá tốt").Count);
        Assert.Contains("(14 đánh giá)", many);   // the count is of all the approved ones
    }

    [Fact]
    public async Task A_review_text_with_markup_is_shown_as_text_and_line_breaks_are_kept_by_the_style()
    {
        await ReviewAsync(ReviewStatus.Approved, 5, "<b>Tên</b>", "<script>alert(1)</script>\ndòng hai");

        var raw = await (await fixture.Client().GetAsync($"/items/{Slug}", TestContext.Current.CancellationToken)).Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", raw);
        Assert.Contains("&lt;b&gt;T", raw);
        Assert.DoesNotContain("<script>alert(1)</script>", raw);
    }

    [Fact]
    public async Task The_home_page_shows_no_reviews_strip_until_one_is_approved_and_then_the_latest_three()
    {
        var visitor = new Visitor(fixture.Client());
        Assert.DoesNotContain("home-reviews", await visitor.PageAsync("/"));

        await ReviewAsync(ReviewStatus.Pending, 5, "Chờ", "Chưa hiện trên trang chủ");
        Assert.DoesNotContain("home-reviews", await visitor.PageAsync("/"));

        for (var n = 1; n <= 4; n++)
        {
            await ReviewAsync(ReviewStatus.Approved, n, $"Khách {n}", $"Lời khen số {n}");
        }

        var home = await visitor.PageAsync("/");
        Assert.Contains("Khách nói gì về hộp quà", home);
        Assert.Equal(3, Regex.Matches(home, "Lời khen số ").Count);
        Assert.DoesNotContain("Lời khen số 1", home);   // the oldest of the four is left out
        Assert.DoesNotContain("Chưa hiện trên trang chủ", home);
        Assert.Contains($"href=\"/items/{Slug}#danh-gia\"", home);
    }

    // ---- the admin ----

    [Fact]
    public async Task Staff_cannot_open_or_decide_reviews()
    {
        var id = await ReviewAsync(ReviewStatus.Pending);
        var staff = await ManagerAsync(AdminRoles.Staff);
        await staff.PageAsync("/admin/account");

        Assert.StartsWith("/admin/denied", AdminTestKit.Where(await staff.GetAsync("/admin/reviews")));
        Assert.StartsWith("/admin/denied", AdminTestKit.Where(await staff.PostAsync($"/admin/reviews/{id}/decide", new() { ["to"] = "approved", ["tab"] = "pending" })));
        Assert.Equal(ReviewStatus.Pending, (await AllAsync()).Single().Status);
    }

    [Fact]
    public async Task A_manager_sees_the_tabs_with_their_counts_approves_and_hides_and_each_is_logged()
    {
        var pending = await ReviewAsync(ReviewStatus.Pending, 4, "Chờ Một", "Đang chờ");
        await ReviewAsync(ReviewStatus.Pending, 2, "Chờ Hai", "Cũng chờ");
        await ReviewAsync(ReviewStatus.Approved, 5, "Đã Duyệt", "Đã duyệt rồi");
        var name = await AdminTestKit.CreateUserAsync(fixture, AdminRoles.Manager);
        var manager = await AdminTestKit.SignedInAsync(fixture, name);

        var page = await manager.PageAsync("/admin/reviews");
        Assert.Contains("Chờ duyệt (2)", page);
        Assert.Contains("Đã duyệt (1)", page);
        Assert.Contains("Đã ẩn (0)", page);
        Assert.Contains("Đang chờ", page);
        Assert.DoesNotContain("Đã duyệt rồi", page);

        var approve = await manager.PostAsync($"/admin/reviews/{pending}/decide", new() { ["to"] = "approved", ["tab"] = "pending" });

        Assert.Equal("/admin/reviews?status=pending", approve.Headers.Location?.OriginalString);
        Assert.Contains("Đã duyệt đánh giá.", await manager.PageAsync(approve.Headers.Location!.OriginalString));
        Assert.Contains("Đang chờ", await new Visitor(fixture.Client()).PageAsync($"/items/{Slug}"));   // public now

        await manager.PostAsync($"/admin/reviews/{pending}/decide", new() { ["to"] = "hidden", ["tab"] = "approved" });
        Assert.DoesNotContain("Đang chờ", await new Visitor(fixture.Client()).PageAsync($"/items/{Slug}"));
        Assert.Contains("Đang chờ", await manager.PageAsync("/admin/reviews?status=hidden"));

        var lines = await fixture.WithDbAsync(db => db.AdminAudit.AsNoTracking().Where(e => e.UserName == name).OrderBy(e => e.Id).ToListAsync());
        Assert.Equal([AuditActions.ReviewDecide, AuditActions.ReviewDecide], lines.Select(l => l.Action));
        Assert.StartsWith("duyệt đánh giá của Chờ Một", lines[0].Summary);
        Assert.StartsWith("ẩn đánh giá của Chờ Một", lines[1].Summary);
        var review = (await AllAsync()).Single(r => r.Id == pending);
        Assert.NotNull(review.DecidedAt);
        Assert.NotNull(review.DecidedBy);
    }

    [Fact]
    public async Task Deciding_twice_a_missing_review_and_a_bad_target_are_notices_and_ten_clicks_at_once_change_it_once()
    {
        var id = await ReviewAsync(ReviewStatus.Pending);
        var manager = await ManagerAsync();
        await manager.PageAsync("/admin/reviews");

        await manager.PostAsync($"/admin/reviews/{id}/decide", new() { ["to"] = "approved", ["tab"] = "pending" });
        var again = await manager.PostAsync($"/admin/reviews/{id}/decide", new() { ["to"] = "approved", ["tab"] = "pending" });
        Assert.Contains("đã ở trạng thái đó rồi", await manager.PageAsync(again.Headers.Location!.OriginalString));

        var missing = await manager.PostAsync("/admin/reviews/999999999/decide", new() { ["to"] = "approved", ["tab"] = "pending" });
        Assert.Contains("Không tìm thấy đánh giá", await manager.PageAsync(missing.Headers.Location!.OriginalString));

        var bad = await manager.PostAsync($"/admin/reviews/{id}/decide", new() { ["to"] = "pending", ["tab"] = "pending" });
        Assert.Contains("Chỉ duyệt hoặc ẩn", await manager.PageAsync(bad.Headers.Location!.OriginalString));

        var other = await ReviewAsync(ReviewStatus.Pending);
        var results = await Task.WhenAll(Enumerable.Range(0, 10).Select(async _ =>
        {
            using var scope = fixture.Factory.Services.CreateScope();
            return (await scope.ServiceProvider.GetRequiredService<AdminReviews>().DecideAsync(other, ReviewStatus.Approved, 1)).Outcome;
        }));
        Assert.Equal(1, results.Count(r => r == ReviewDecision.Done));
        Assert.Equal(9, results.Count(r => r == ReviewDecision.Same));
    }

    [Fact]
    public async Task A_review_text_with_markup_is_shown_as_text_in_the_admin_too()
    {
        await ReviewAsync(ReviewStatus.Pending, 5, "Tên", "<img src=x onerror=alert(1)>");
        var manager = await ManagerAsync();

        var raw = await (await manager.GetAsync("/admin/reviews")).Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Contains("&lt;img src=x onerror=alert(1)&gt;", raw);
        Assert.DoesNotContain("<img src=x", raw);
    }
}
