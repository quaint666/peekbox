using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Peekbox.Web.Data;
using Peekbox.Web.Security.Admin;
using Peekbox.Web.Services;

using static Peekbox.Tests.AdminOrdersKit;

namespace Peekbox.Tests;

// The audit log (wave 4a): every admin change writes a line (who, what, to what, a summary); no password is ever in it; only an Owner
// reads it; old lines are purged after a year.
[Collection(DatabaseCollection.Name)]
public class AdminAuditTests(PeekboxFixture fixture) : IAsyncLifetime
{
    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    // The items a test made for itself go with the test: the catalogue tests count every item in the shared database.
    public async ValueTask DisposeAsync() => await AdminTestKit.DeleteTestProductsAsync(fixture);

    private async Task<(Visitor Visitor, string UserName)> SignedInAsync(string role = AdminRoles.Owner)
    {
        var name = await AdminTestKit.CreateUserAsync(fixture, role);
        return (await AdminTestKit.SignedInAsync(fixture, name), name);
    }

    private Task<List<AdminAuditEntry>> LinesAsync(string userName) =>
        fixture.WithDbAsync(db => db.AdminAudit.AsNoTracking().Where(e => e.UserName == userName).OrderBy(e => e.Id).ToListAsync());

    [Fact]
    public async Task An_order_move_a_cancel_and_a_note_each_write_a_line_with_the_person_and_the_order()
    {
        var (visitor, user) = await SignedInAsync();
        var id = await OrderAsync(fixture, AdminOrdersKit.Day());
        var second = await OrderAsync(fixture, AdminOrdersKit.Day());
        await visitor.PageAsync($"/admin/orders?date=&order={id}");

        await visitor.PostAsync($"/admin/orders/{id}/save", new() { ["from"] = "new", ["to"] = "preparing", ["trackingCode"] = "", ["adminNote"] = "" });
        await visitor.PostAsync($"/admin/orders/{id}/save", new() { ["from"] = "preparing", ["to"] = "preparing", ["trackingCode"] = "VN1", ["adminNote"] = "" });
        await visitor.PostAsync($"/admin/orders/{second}/save", new() { ["from"] = "new", ["to"] = "cancelled", ["trackingCode"] = "", ["adminNote"] = "" });

        var lines = await LinesAsync(user);
        Assert.Equal([AuditActions.OrderStatus, AuditActions.OrderEdit, AuditActions.OrderCancel], lines.Select(l => l.Action));
        Assert.Equal($"PEEK{id:D6}", lines[0].Target);
        Assert.Equal("Mới → Đang chuẩn bị", lines[0].Summary);
        Assert.Equal(("Mới → Đã huỷ", $"PEEK{second:D6}"), (lines[2].Summary, lines[2].Target));
        Assert.All(lines, l => Assert.NotEqual(0, l.UserId));
    }

    [Fact]
    public async Task A_refused_move_writes_nothing()
    {
        var (visitor, user) = await SignedInAsync();
        var id = await OrderAsync(fixture, AdminOrdersKit.Day());
        await visitor.PageAsync($"/admin/orders?date=&order={id}");

        await visitor.PostAsync($"/admin/orders/{id}/save", new() { ["from"] = "new", ["to"] = "delivered", ["trackingCode"] = "", ["adminNote"] = "" });

        Assert.Empty(await LinesAsync(user));
    }

    [Fact]
    public async Task An_item_save_writes_what_changed_and_a_save_with_no_change_writes_nothing()
    {
        var (visitor, user) = await SignedInAsync();
        var (id, name) = await ItemAsync(stock: 10, price: 100_000);
        await visitor.PageAsync($"/admin/items?item={id}");
        Dictionary<string, string> Form(string stock, string price) => new()
        {
            ["name"] = name, ["brand"] = "Hãng thử", ["origin"] = "Việt Nam", ["weight"] = "200", ["price"] = price, ["stock"] = stock, ["stockWas"] = "10",
            ["expiry"] = "", ["description"] = "Mô tả thử.", ["filterQ"] = "", ["filterStatus"] = "", ["filterCategory"] = "",
        };

        await visitor.PostAsync($"/admin/items/{id}/save", Form("10", "100000"));
        Assert.Empty(await LinesAsync(user));

        await visitor.PostAsync($"/admin/items/{id}/save", Form("8", "120000"));

        var line = Assert.Single(await LinesAsync(user));
        Assert.Equal((AuditActions.ItemSave, $"item:{id}"), (line.Action, line.Target));
        Assert.Equal($"{name}: tồn kho 10 → 8; giá 100.000đ → 120.000đ", line.Summary);
    }

    private async Task<(int Id, string Name)> ItemAsync(int stock, long price)
    {
        var name = "Món nhật ký " + Guid.NewGuid().ToString("N")[..8];
        var id = await fixture.WithDbAsync(async db =>
        {
            var category = await db.Categories.AsNoTracking().OrderBy(c => c.SortOrder).FirstAsync();
            var product = new Product
            {
                Slug = "zz-test-" + Guid.NewGuid().ToString("N")[..12], CategoryId = category.Id, Name = name, Brand = "Hãng thử", Origin = "Việt Nam",
                WeightGrams = 200, PriceVnd = price, Stock = stock, Description = "Mô tả thử.", ImagePath = "/images/x.webp",
            };
            db.Products.Add(product);
            await db.SaveChangesAsync();
            return product.Id;
        });
        return (id, name);
    }

    [Fact]
    public async Task Coupons_and_users_write_lines_and_never_a_password()
    {
        var (visitor, user) = await SignedInAsync();
        var code = "A" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        await visitor.PageAsync("/admin/coupons?create=true");
        await visitor.PostAsync("/admin/coupons/0/save", new() { ["code"] = code, ["kind"] = "percent", ["value"] = "10", ["minGoods"] = "", ["from"] = "", ["to"] = "", ["maxUses"] = "" });
        var couponId = await fixture.WithDbAsync(db => db.Coupons.Where(c => c.Code == code).Select(c => c.Id).SingleAsync());
        await visitor.PostAsync($"/admin/coupons/{couponId}/save", new() { ["kind"] = "percent", ["value"] = "15", ["minGoods"] = "", ["from"] = "", ["to"] = "", ["maxUses"] = "" });

        var person = "p" + Guid.NewGuid().ToString("N")[..8];
        const string secret = "never-in-the-log-9876";
        await visitor.PageAsync("/admin/users?create=true");
        await visitor.PostAsync("/admin/users/0/save", new() { ["userName"] = person, ["displayName"] = "Người Mới", ["role"] = "Staff", ["active"] = "yes", ["password"] = secret });
        var personId = await fixture.WithDbAsync(db => db.Users.Where(u => u.UserName == person).Select(u => u.Id).SingleAsync());
        await visitor.PostAsync($"/admin/users/{personId}/password", new() { ["password"] = secret + "2" });
        await visitor.PostAsync($"/admin/users/{personId}/save", new() { ["displayName"] = "Người Mới", ["role"] = "Manager", ["active"] = "yes" });

        var lines = await LinesAsync(user);
        Assert.Equal([AuditActions.CouponCreate, AuditActions.CouponSave, AuditActions.UserCreate, AuditActions.UserReset, AuditActions.UserSave], lines.Select(l => l.Action));
        Assert.Contains("mức giảm Giảm 10% → Giảm 15%", lines[1].Summary);
        Assert.Contains("vai trò Nhân viên → Quản lý", lines[4].Summary);
        Assert.DoesNotContain(lines, l => l.Summary.Contains("never-in-the-log") || l.Target.Contains("never-in-the-log"));
    }

    [Fact]
    public async Task A_settings_save_writes_what_changed_by_name_and_the_old_and_new_number()
    {
        var (visitor, user) = await SignedInAsync();
        var store = fixture.Factory.Services.GetRequiredService<SettingsStore>();
        var before = store.Current;
        try
        {
            await visitor.PageAsync("/admin/settings");
            await visitor.PostAsync("/admin/settings", new()
            {
                ["phone"] = "0912 345 678", ["email"] = before.Shop.Email, ["address"] = before.Shop.Address, ["supportHours"] = before.Shop.SupportHours,
                ["zaloUrl"] = before.Shop.ZaloUrl, ["ordersPerWindow"] = (before.OrdersPerWindow + 1).ToString(),
            });

            var line = Assert.Single(await LinesAsync(user));
            Assert.Equal((AuditActions.SettingsSave, "settings"), (line.Action, line.Target));
            Assert.Equal($"điện thoại; số đơn mỗi khung giờ {before.OrdersPerWindow} → {before.OrdersPerWindow + 1}", line.Summary);
        }
        finally
        {
            await fixture.WithDbAsync(db => db.ShopSettings.ExecuteDeleteAsync());
            store.Replace(before);
        }
    }

    [Fact]
    public async Task The_log_is_read_by_an_owner_only_and_the_filter_finds_a_person_and_a_kind()
    {
        var (owner, name) = await SignedInAsync();
        await owner.PageAsync("/admin/account");
        foreach (var role in new[] { AdminRoles.Manager, AdminRoles.Staff })
        {
            var other = await AdminTestKit.SignedInAsync(fixture, await AdminTestKit.CreateUserAsync(fixture, role));
            Assert.StartsWith("/admin/denied", AdminTestKit.Where(await other.GetAsync("/admin/audit")));
        }

        await fixture.WithDbAsync(async db =>
        {
            db.AdminAudit.AddRange(
                new AdminAuditEntry { At = TestClock.Instance.GetUtcNow(), UserId = 1, UserName = name, Action = AuditActions.ItemSave, Target = "item:1", Summary = "dòng một" },
                new AdminAuditEntry { At = TestClock.Instance.GetUtcNow(), UserId = 1, UserName = name, Action = AuditActions.CouponSave, Target = "coupon:1", Summary = "dòng hai" });
            await db.SaveChangesAsync();
            return 0;
        });

        var all = await owner.PageAsync($"/admin/audit?user={name}");
        Assert.Contains("dòng một", all);
        Assert.Contains("dòng hai", all);
        var onlyItems = await owner.PageAsync($"/admin/audit?user={name.ToUpperInvariant()}&kind={AuditActions.ItemSave}");
        Assert.Contains("dòng một", onlyItems);
        Assert.DoesNotContain("dòng hai", onlyItems);
    }

    [Fact]
    public async Task A_summary_with_markup_is_shown_as_text()
    {
        var (owner, name) = await SignedInAsync();
        await fixture.WithDbAsync(async db =>
        {
            db.AdminAudit.Add(new AdminAuditEntry { At = TestClock.Instance.GetUtcNow(), UserId = 1, UserName = name, Action = AuditActions.ItemSave, Target = "item:1", Summary = "<img src=x onerror=alert(1)>" });
            await db.SaveChangesAsync();
            return 0;
        });

        var raw = await (await owner.GetAsync($"/admin/audit?user={name}")).Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Contains("&lt;img src=x onerror=alert(1)&gt;", raw);
        Assert.DoesNotContain("<img src=x", raw);
    }

    [Fact]
    public async Task The_pages_hold_fifty_lines_and_a_page_far_out_is_empty_not_an_error()
    {
        var (owner, name) = await SignedInAsync();
        await fixture.WithDbAsync(async db =>
        {
            db.AdminAudit.AddRange(Enumerable.Range(1, 120).Select(n => new AdminAuditEntry { At = TestClock.Instance.GetUtcNow(), UserId = 1, UserName = name, Action = AuditActions.ItemSave, Target = "item:1", Summary = $"dòng số {n:D3}" }));
            await db.SaveChangesAsync();
            return 0;
        });

        var one = await owner.PageAsync($"/admin/audit?user={name}");
        var three = await owner.PageAsync($"/admin/audit?user={name}&page=3");

        Assert.Equal(50, System.Text.RegularExpressions.Regex.Matches(one, "dòng số ").Count);
        Assert.Contains("dòng số 120", one);
        Assert.Contains("Trang sau", one);
        Assert.Equal(20, System.Text.RegularExpressions.Regex.Matches(three, "dòng số ").Count);
        Assert.DoesNotContain("Trang sau", three);
        foreach (var bad in new[] { "0", "-4", "999999", "abc" })
        {
            Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync($"/admin/audit?user={name}&page={bad}")).StatusCode);
        }
    }

    [Fact]
    public async Task Lines_older_than_a_year_are_purged_and_newer_ones_stay()
    {
        var (_, name) = await SignedInAsync();
        await fixture.WithDbAsync(async db =>
        {
            db.AdminAudit.AddRange(
                new AdminAuditEntry { At = TestClock.Instance.GetUtcNow().AddDays(-366), UserId = 1, UserName = name, Action = AuditActions.ItemSave, Target = "old", Summary = "cũ" },
                new AdminAuditEntry { At = TestClock.Instance.GetUtcNow().AddDays(-364), UserId = 1, UserName = name, Action = AuditActions.ItemSave, Target = "new", Summary = "mới" });
            await db.SaveChangesAsync();
            return 0;
        });

        using var scope = fixture.Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AdminAudit>().PurgeAsync(TestContext.Current.CancellationToken);

        var left = await LinesAsync(name);
        Assert.Equal(["new"], left.Select(l => l.Target));
    }
}
