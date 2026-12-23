using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Peekbox.Web.Data;
using Peekbox.Web.Security.Admin;
using Peekbox.Web.Services;

namespace Peekbox.Tests;

// The users screen (F59, Owner only): making people, changing a role or a name, switching a person off, a new password, and the rule
// that the last active Owner can never be demoted or switched off (a database lock; the parallel test fires real simultaneous saves).
[Collection(DatabaseCollection.Name)]
public class AdminUsersTests(PeekboxFixture fixture)
{
    private const string NewPassword = "another-long-pass-9";

    private async Task<(Visitor Visitor, string UserName, int Id)> OwnerAsync()
    {
        var name = await AdminTestKit.CreateUserAsync(fixture, AdminRoles.Owner);
        var id = await fixture.WithDbAsync(db => db.Users.Where(u => u.UserName == name).Select(u => u.Id).SingleAsync());
        return (await AdminTestKit.SignedInAsync(fixture, name), name, id);
    }

    private async Task<int> IdOfAsync(string userName) => await fixture.WithDbAsync(db => db.Users.Where(u => u.UserName == userName).Select(u => u.Id).SingleAsync());

    private static Dictionary<string, string> Form(string userName = "", string display = "Người mới", string role = AdminRoles.Staff, string active = "yes", string password = "") => new()
    {
        ["userName"] = userName, ["displayName"] = display, ["role"] = role, ["active"] = active, ["password"] = password,
    };

    private static async Task<HttpResponseMessage> SaveAsync(Visitor visitor, int id, Dictionary<string, string> form)
    {
        await visitor.PageAsync(id == 0 ? "/admin/users?create=true" : $"/admin/users?user={id}");
        return await visitor.PostAsync($"/admin/users/{id}/save", form);
    }

    private static string NewName() => "u" + Guid.NewGuid().ToString("N")[..10];

    // Every other active Owner is switched off for the length of the test (the test collection runs one test at a time), so "the last
    // active Owner" can be tested; they are switched on again after.
    private async Task WithOnlyTheseOwnersAsync(int[] keep, Func<Task> test)
    {
        var others = await fixture.WithDbAsync(db => db.Users.Where(u => u.IsActive && !keep.Contains(u.Id)
            && db.UserRoles.Any(r => r.UserId == u.Id && r.RoleId == AdminRoles.Id(AdminRoles.Owner))).Select(u => u.Id).ToListAsync());
        await fixture.WithDbAsync(db => db.Users.Where(u => others.Contains(u.Id)).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsActive, false)));
        try
        {
            await test();
        }
        finally
        {
            await fixture.WithDbAsync(db => db.Users.Where(u => others.Contains(u.Id)).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsActive, true)));
        }
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    [Fact]
    public async Task A_new_person_is_dated_by_the_apps_clock()
    {
        var then = new DateTimeOffset(2030, 5, 6, 7, 8, 9, TimeSpan.Zero);
        var name = NewName();
        using var scope = fixture.Factory.Services.CreateScope();
        var adminUsers = ActivatorUtilities.CreateInstance<AdminUsers>(scope.ServiceProvider, new FixedClock(then));

        var result = await adminUsers.SaveAsync(0, new(name, "Người mới", AdminRoles.Staff, "yes", NewPassword), TestContext.Current.CancellationToken);

        Assert.Equal(UserSave.Saved, result.Outcome);
        Assert.Equal(then, await fixture.WithDbAsync(db => db.Users.Where(u => u.UserName == name).Select(u => u.CreatedAt).SingleAsync()));
    }

    [Fact]
    public async Task Only_an_owner_opens_the_users_screen_or_posts_its_forms()
    {
        foreach (var role in new[] { AdminRoles.Manager, AdminRoles.Staff })
        {
            var visitor = await AdminTestKit.SignedInAsync(fixture, await AdminTestKit.CreateUserAsync(fixture, role));
            var name = NewName();

            Assert.StartsWith("/admin/denied", AdminTestKit.Where(await visitor.GetAsync("/admin/users")));
            await visitor.PageAsync("/admin/account");
            Assert.StartsWith("/admin/denied", AdminTestKit.Where(await visitor.PostAsync("/admin/users/0/save", Form(name, password: NewPassword))));
            Assert.StartsWith("/admin/denied", AdminTestKit.Where(await visitor.PostAsync("/admin/users/1/password", new() { ["password"] = NewPassword })));
            Assert.False(await fixture.WithDbAsync(db => db.Users.AnyAsync(u => u.UserName == name)));
        }
    }

    [Fact]
    public async Task An_owner_makes_a_person_who_can_sign_in_with_the_role_given()
    {
        var (owner, _, _) = await OwnerAsync();
        var name = NewName();

        var response = await SaveAsync(owner, 0, Form(name, "Lê Thị Hoa", AdminRoles.Manager, password: NewPassword));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var id = await IdOfAsync(name);
        Assert.Equal($"/admin/users?user={id}", response.Headers.Location?.OriginalString);
        Assert.Contains("Đã tạo tài khoản.", await owner.PageAsync(response.Headers.Location!.OriginalString));
        var created = await AdminTestKit.SignedInAsync(fixture, name, NewPassword);
        Assert.Contains("Lê Thị Hoa", await created.PageAsync("/admin/orders"));
        Assert.Equal(HttpStatusCode.OK, (await created.GetAsync("/admin/coupons")).StatusCode);   // a Manager
        Assert.StartsWith("/admin/denied", AdminTestKit.Where(await created.GetAsync("/admin/users")));
    }

    [Theory]
    [InlineData("userName", "ab")]
    [InlineData("userName", "có dấu")]
    [InlineData("userName", "a b c d")]
    [InlineData("password", "short")]
    [InlineData("password", "aaaaaaaaaaaa")]
    [InlineData("displayName", "  ")]
    [InlineData("role", "Admin")]
    [InlineData("active", "maybe")]
    public async Task A_bad_box_gives_a_page_with_the_problem_and_makes_nobody(string box, string value)
    {
        var (owner, _, _) = await OwnerAsync();
        var name = NewName();
        var form = Form(name, password: NewPassword);
        form[box] = value;
        var before = await fixture.WithDbAsync(db => db.Users.CountAsync());

        var response = await SaveAsync(owner, 0, form);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await owner.TextAsync(response);
        Assert.Contains("Chưa lưu được:", page);
        Assert.DoesNotContain(NewPassword, page);
        Assert.Equal(before, await fixture.WithDbAsync(db => db.Users.CountAsync()));
    }

    [Fact]
    public async Task A_user_name_that_exists_is_a_message_and_makes_no_second_person()
    {
        var (owner, existing, _) = await OwnerAsync();

        var response = await SaveAsync(owner, 0, Form(existing.ToUpperInvariant(), password: NewPassword));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("đã có người dùng", await owner.TextAsync(response));
        Assert.Equal(1, await fixture.WithDbAsync(db => db.Users.CountAsync(u => u.NormalizedUserName == existing.ToUpperInvariant())));
    }

    [Fact]
    public async Task A_role_and_a_name_change_count_at_once_and_a_switch_off_ends_the_session()
    {
        var (owner, _, _) = await OwnerAsync();
        var name = await AdminTestKit.CreateUserAsync(fixture, AdminRoles.Staff, displayName: "Tên cũ");
        var id = await IdOfAsync(name);
        var staff = await AdminTestKit.SignedInAsync(fixture, name);
        Assert.StartsWith("/admin/denied", AdminTestKit.Where(await staff.GetAsync("/admin/coupons")));

        await SaveAsync(owner, id, Form(display: "Tên mới", role: AdminRoles.Manager));

        Assert.Equal(HttpStatusCode.OK, (await staff.GetAsync("/admin/coupons")).StatusCode);   // the very next request
        Assert.Contains("Tên mới", await staff.PageAsync("/admin/orders"));

        await SaveAsync(owner, id, Form(display: "Tên mới", role: AdminRoles.Manager, active: "no"));

        Assert.StartsWith("/admin/login", AdminTestKit.Where(await staff.GetAsync("/admin/orders")));
        var again = new Visitor(fixture.Client());
        await again.PageAsync("/admin/login");
        Assert.Equal(HttpStatusCode.OK, (await again.PostAsync("/admin/login", new() { ["userName"] = name, ["password"] = AdminTestKit.Password })).StatusCode);   // refused: the login page again
    }

    [Fact]
    public async Task The_last_active_owner_cannot_be_demoted_or_switched_off_but_one_of_two_can()
    {
        var (owner, _, ownerId) = await OwnerAsync();
        var (_, _, secondId) = await OwnerAsync();
        await WithOnlyTheseOwnersAsync([ownerId], async () =>
        {
            var demote = await SaveAsync(owner, ownerId, Form(display: "Chủ", role: AdminRoles.Manager));
            Assert.Contains("chủ cửa hàng đang hoạt động cuối cùng", await owner.PageAsync(demote.Headers.Location!.OriginalString));
            var off = await SaveAsync(owner, ownerId, Form(display: "Chủ", role: AdminRoles.Owner, active: "no"));
            Assert.Contains("chủ cửa hàng đang hoạt động cuối cùng", await owner.PageAsync(off.Headers.Location!.OriginalString));
            Assert.True(await fixture.WithDbAsync(db => db.Users.AnyAsync(u => u.Id == ownerId && u.IsActive && db.UserRoles.Any(r => r.UserId == u.Id && r.RoleId == AdminRoles.Id(AdminRoles.Owner)))));

            // a second owner is switched on, so the first may now step down
            await fixture.WithDbAsync(db => db.Users.Where(u => u.Id == secondId).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsActive, true)));
            var ok = await SaveAsync(owner, ownerId, Form(display: "Chủ", role: AdminRoles.Manager));
            Assert.Equal($"/admin/users?user={ownerId}", ok.Headers.Location?.OriginalString);
            Assert.False(await fixture.WithDbAsync(db => db.UserRoles.AnyAsync(r => r.UserId == ownerId && r.RoleId == AdminRoles.Id(AdminRoles.Owner))));   // now a Manager
        });
    }

    [Fact]
    public async Task Two_owners_removing_each_other_at_the_same_moment_leave_one_owner()
    {
        var (_, _, a) = await OwnerAsync();
        var (_, _, b) = await OwnerAsync();
        await WithOnlyTheseOwnersAsync([a, b], async () =>
        {
            for (var round = 0; round < 5; round++)
            {
                await fixture.WithDbAsync(db => db.Users.Where(u => u.Id == a || u.Id == b).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsActive, true)));
                await fixture.WithDbAsync(async db =>
                {
                    await db.UserRoles.Where(r => r.UserId == a || r.UserId == b).ExecuteDeleteAsync();
                    db.UserRoles.AddRange(new Microsoft.AspNetCore.Identity.IdentityUserRole<int> { UserId = a, RoleId = 1 }, new Microsoft.AspNetCore.Identity.IdentityUserRole<int> { UserId = b, RoleId = 1 });
                    await db.SaveChangesAsync();
                    return 0;
                });

                var results = await Task.WhenAll(new[] { a, b }.Select(async id =>
                {
                    using var scope = fixture.Factory.Services.CreateScope();
                    var users = scope.ServiceProvider.GetRequiredService<AdminUsers>();
                    return (await users.SaveAsync(id, new AdminUserForm(null, "Tên", AdminRoles.Manager, "yes", null))).Outcome;
                }));

                Assert.Equal(1, results.Count(r => r == UserSave.Saved));
                Assert.Equal(1, results.Count(r => r == UserSave.LastOwner));
                Assert.Equal(1, await fixture.WithDbAsync(db => db.UserRoles.CountAsync(r => (r.UserId == a || r.UserId == b) && r.RoleId == 1)));
            }
        });
    }

    [Fact]
    public async Task A_new_password_works_at_once_ends_the_other_session_and_clears_a_lock()
    {
        var (owner, _, _) = await OwnerAsync();
        var name = await AdminTestKit.CreateUserAsync(fixture, AdminRoles.Staff);
        var id = await IdOfAsync(name);
        var oldSession = await AdminTestKit.SignedInAsync(fixture, name);
        await fixture.WithDbAsync(db => db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.LockoutEnd, TestClock.Instance.GetUtcNow().AddMinutes(10)).SetProperty(u => u.AccessFailedCount, 3)));
        await owner.PageAsync($"/admin/users?user={id}");

        var response = await owner.PostAsync($"/admin/users/{id}/password", new() { ["password"] = NewPassword });

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("Đã đặt mật khẩu mới.", await owner.PageAsync(response.Headers.Location!.OriginalString));
        Assert.StartsWith("/admin/login", AdminTestKit.Where(await oldSession.GetAsync("/admin/orders")));
        await AdminTestKit.SignedInAsync(fixture, name, NewPassword);   // asserts the redirect of a good sign-in
    }

    [Theory]
    [InlineData("short")]
    [InlineData("aaaaaaaaaaaa")]
    [InlineData("")]
    public async Task A_new_password_that_breaks_the_rules_changes_nothing(string password)
    {
        var (owner, _, _) = await OwnerAsync();
        var name = await AdminTestKit.CreateUserAsync(fixture, AdminRoles.Staff);
        var id = await IdOfAsync(name);
        await owner.PageAsync($"/admin/users?user={id}");

        var response = await owner.PostAsync($"/admin/users/{id}/password", new() { ["password"] = password });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain(password.Length > 0 ? password + "\"" : "~~", await owner.TextAsync(response));
        await AdminTestKit.SignedInAsync(fixture, name);   // the old password still works
    }

    [Fact]
    public async Task A_missing_person_is_a_notice_never_an_error()
    {
        var (owner, _, _) = await OwnerAsync();

        var save = await SaveAsync(owner, 999_999_999, Form());
        Assert.Contains("Không tìm thấy tài khoản", await owner.PageAsync(save.Headers.Location!.OriginalString));   // shown once

        var password = await owner.PostAsync("/admin/users/999999999/password", new() { ["password"] = NewPassword });
        Assert.Contains("Không tìm thấy tài khoản", await owner.PageAsync(password.Headers.Location!.OriginalString));
    }
}
