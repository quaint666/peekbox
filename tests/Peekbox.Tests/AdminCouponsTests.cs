using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Peekbox.Web.Data;
using Peekbox.Web.Security.Admin;
using Peekbox.Web.Services;

namespace Peekbox.Tests;

// The coupons screen (F59): Manager and Owner make and edit codes; nobody deletes one; an edit never touches the use counter.
[Collection(DatabaseCollection.Name)]
public class AdminCouponsTests(PeekboxFixture fixture)
{
    private async Task<Visitor> SignedInAsync(string role) =>
        await AdminTestKit.SignedInAsync(fixture, await AdminTestKit.CreateUserAsync(fixture, role));

    private static string NewCode() => "T" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();

    private static Dictionary<string, string> Form(string code, string kind = "percent", string value = "10", string min = "", string from = "", string to = "", string max = "") => new()
    {
        ["code"] = code, ["kind"] = kind, ["value"] = value, ["minGoods"] = min, ["from"] = from, ["to"] = to, ["maxUses"] = max,
    };

    private static async Task<HttpResponseMessage> SaveAsync(Visitor visitor, int id, Dictionary<string, string> form)
    {
        await visitor.PageAsync(id == 0 ? "/admin/coupons?create=true" : $"/admin/coupons?coupon={id}");
        return await visitor.PostAsync($"/admin/coupons/{id}/save", form);
    }

    private Task<Coupon> FindAsync(string code) => fixture.WithDbAsync(db => db.Coupons.AsNoTracking().SingleAsync(c => c.Code == code));

    [Fact]
    public async Task Staff_cannot_open_or_post_the_coupons_screen()
    {
        var visitor = await SignedInAsync(AdminRoles.Staff);

        var code = NewCode();
        var page = await visitor.GetAsync("/admin/coupons");
        await visitor.PageAsync("/admin/account");   // a form token
        var post = await visitor.PostAsync("/admin/coupons/0/save", Form(code));

        Assert.StartsWith("/admin/denied", AdminTestKit.Where(page));
        Assert.StartsWith("/admin/denied", AdminTestKit.Where(post));
        Assert.Equal(0, await fixture.WithDbAsync(db => db.Coupons.CountAsync(c => c.Code == code)));
    }

    [Fact]
    public async Task A_manager_makes_a_code_in_upper_case_and_it_works_in_the_cart_rules()
    {
        var code = NewCode();
        var visitor = await SignedInAsync(AdminRoles.Manager);

        var response = await SaveAsync(visitor, 0, Form(code.ToLowerInvariant(), "fixed", "20.000", min: "100000", from: "2031-01-01", to: "2031-02-01", max: "5"));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var coupon = await FindAsync(code);
        Assert.Equal((CouponKind.Fixed, 20_000L, 100_000L, 5, 0), (coupon.Kind, coupon.Value, coupon.MinGoodsVnd, coupon.MaxUses, coupon.Uses));
        Assert.Equal((new DateOnly(2031, 1, 1), new DateOnly(2031, 2, 1)), (coupon.ValidFrom, coupon.ValidTo));
        Assert.Contains("Đã tạo mã giảm giá.", await visitor.PageAsync(response.Headers.Location!.OriginalString));
        Assert.Contains(code, await visitor.PageAsync("/admin/coupons"));
    }

    [Fact]
    public async Task A_code_that_exists_is_a_message_not_an_error_and_makes_no_second_row()
    {
        var code = NewCode();
        var visitor = await SignedInAsync(AdminRoles.Owner);
        await SaveAsync(visitor, 0, Form(code));

        var again = await SaveAsync(visitor, 0, Form(code.ToLowerInvariant(), value: "50"));

        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Contains($"Đã có mã {code}", await visitor.TextAsync(again));
        Assert.Equal(1, await fixture.WithDbAsync(db => db.Coupons.CountAsync(c => c.Code == code)));
        Assert.Equal(10, (await FindAsync(code)).Value);
    }

    [Fact]
    public async Task Parallel_makes_of_the_same_code_leave_exactly_one_row()
    {
        var code = NewCode();

        var results = await Task.WhenAll(Enumerable.Range(0, 10).Select(async _ =>
        {
            using var scope = fixture.Factory.Services.CreateScope();
            var coupons = scope.ServiceProvider.GetRequiredService<AdminCoupons>();
            return (await coupons.SaveAsync(0, new AdminCouponForm(code, "percent", "10", "", "", "", ""))).Outcome;
        }));

        Assert.Equal(1, results.Count(r => r == CouponSave.Saved));
        Assert.Equal(1, await fixture.WithDbAsync(db => db.Coupons.CountAsync(c => c.Code == code)));
    }

    [Fact]
    public async Task An_edit_changes_the_numbers_but_not_the_code_nor_the_uses()
    {
        var code = NewCode();
        var visitor = await SignedInAsync(AdminRoles.Manager);
        await SaveAsync(visitor, 0, Form(code));
        var made = await FindAsync(code);
        await fixture.WithDbAsync(db => db.Coupons.Where(c => c.Id == made.Id).ExecuteUpdateAsync(s => s.SetProperty(c => c.Uses, 3)));

        var response = await SaveAsync(visitor, made.Id, Form("OTHER", "percent", "25", max: "9"));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var coupon = await FindAsync(code);
        Assert.Equal((25L, 9, 3), (coupon.Value, coupon.MaxUses, coupon.Uses));
        Assert.Equal(0, await fixture.WithDbAsync(db => db.Coupons.CountAsync(c => c.Code == "OTHER")));
    }

    [Theory]
    [InlineData("code", "ab")]
    [InlineData("code", "has space!")]
    [InlineData("code", "mã-có-dấu")]
    [InlineData("value", "0")]
    [InlineData("value", "101")]
    [InlineData("value", "x")]
    [InlineData("minGoods", "-5")]
    [InlineData("from", "2031-13-01")]
    [InlineData("maxUses", "0")]
    [InlineData("kind", "bogus")]
    public async Task A_bad_box_gives_a_page_with_the_problem_and_saves_nothing(string box, string value)
    {
        var code = NewCode();
        var visitor = await SignedInAsync(AdminRoles.Manager);
        var form = Form(code);
        form[box] = value;
        var before = await fixture.WithDbAsync(db => db.Coupons.CountAsync());

        var response = await SaveAsync(visitor, 0, form);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Chưa lưu được:", await visitor.TextAsync(response));
        Assert.Equal(before, await fixture.WithDbAsync(db => db.Coupons.CountAsync()));
    }

    [Fact]
    public async Task A_percent_over_100_and_an_end_before_the_start_are_refused()
    {
        var visitor = await SignedInAsync(AdminRoles.Manager);

        Assert.Contains("1 đến 100", await visitor.TextAsync(await SaveAsync(visitor, 0, Form(NewCode(), value: "150"))));
        Assert.Contains("không được trước ngày bắt đầu", await visitor.TextAsync(await SaveAsync(visitor, 0, Form(NewCode(), from: "2031-05-01", to: "2031-04-01"))));
    }

    [Fact]
    public async Task A_missing_coupon_is_a_notice_never_an_error()
    {
        var visitor = await SignedInAsync(AdminRoles.Manager);

        var response = await SaveAsync(visitor, 999_999_999, Form("X"));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("Không tìm thấy mã giảm giá", await visitor.PageAsync(response.Headers.Location!.OriginalString));
    }

    [Fact]
    public async Task The_list_says_in_use_not_started_expired_and_used_up()
    {
        var today = TestDates.TodayInVietnam;
        var (live, future, past, used) = (NewCode(), NewCode(), NewCode(), NewCode());
        await fixture.WithDbAsync(async db =>
        {
            db.Coupons.AddRange(
                new Coupon { Code = live, Kind = CouponKind.Percent, Value = 5 },
                new Coupon { Code = future, Kind = CouponKind.Percent, Value = 5, ValidFrom = today.AddDays(10) },
                new Coupon { Code = past, Kind = CouponKind.Percent, Value = 5, ValidTo = today.AddDays(-1) },
                new Coupon { Code = used, Kind = CouponKind.Percent, Value = 5, MaxUses = 2, Uses = 2 });
            await db.SaveChangesAsync();
            return 0;
        });
        var page = await (await SignedInAsync(AdminRoles.Owner)).PageAsync("/admin/coupons");

        string StateOf(string code)
        {
            var from = page.IndexOf(">" + code + "</a>", StringComparison.Ordinal);
            var cell = page[from..page.IndexOf("</tr>", from, StringComparison.Ordinal)];
            return new[] { "Đang dùng", "Chưa bắt đầu", "Hết hạn", "Hết lượt" }.Single(label => cell.Contains(label));
        }

        Assert.Equal("Đang dùng", StateOf(live));
        Assert.Equal("Chưa bắt đầu", StateOf(future));
        Assert.Equal("Hết hạn", StateOf(past));
        Assert.Equal("Hết lượt", StateOf(used));
    }
}
