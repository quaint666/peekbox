using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Peekbox.Web.Data;
using Peekbox.Web.Security.Admin;
using Peekbox.Web.Services;

namespace Peekbox.Tests;

// The settings screen (F59, Owner only): the contact details, the banner and the orders a window takes move to the database. A save
// shows on the next request, a row wins over the configuration, a wrong number is refused when it is saved. Every test puts the
// configuration's values back (and removes the row) at the end, because the settings are shared by every test.
[Collection(DatabaseCollection.Name)]
public class AdminSettingsTests(PeekboxFixture fixture)
{
    private SettingsStore Store => fixture.Factory.Services.GetRequiredService<SettingsStore>();

    private async Task<Visitor> OwnerAsync() => await AdminTestKit.SignedInAsync(fixture, await AdminTestKit.CreateUserAsync(fixture, AdminRoles.Owner));

    private async Task RestoringAsync(Func<Task> test)
    {
        var before = Store.Current;
        try
        {
            await test();
        }
        finally
        {
            await fixture.WithDbAsync(db => db.ShopSettings.ExecuteDeleteAsync());
            Store.Replace(before);
        }
    }

    private static Dictionary<string, string> Form(
        string phone = "0901 234 567", string email = "hello@peekbox.vn", string address = "1 Nguyễn Huệ, Quận 1", string hours = "8:00 – 20:00",
        string zalo = "https://zalo.me/0901234567", string banner = "", string perWindow = "12") => new()
    {
        ["phone"] = phone, ["email"] = email, ["address"] = address, ["supportHours"] = hours, ["zaloUrl"] = zalo, ["bannerOccasion"] = banner, ["ordersPerWindow"] = perWindow,
    };

    private static async Task<HttpResponseMessage> SaveAsync(Visitor visitor, Dictionary<string, string> form)
    {
        await visitor.PageAsync("/admin/settings");
        return await visitor.PostAsync("/admin/settings", form);
    }

    [Fact]
    public async Task Only_an_owner_opens_the_settings_or_posts_them()
    {
        await RestoringAsync(async () =>
        {
            foreach (var role in new[] { AdminRoles.Manager, AdminRoles.Staff })
            {
                var visitor = await AdminTestKit.SignedInAsync(fixture, await AdminTestKit.CreateUserAsync(fixture, role));
                Assert.StartsWith("/admin/denied", AdminTestKit.Where(await visitor.GetAsync("/admin/settings")));
                await visitor.PageAsync("/admin/account");
                Assert.StartsWith("/admin/denied", AdminTestKit.Where(await visitor.PostAsync("/admin/settings", Form(phone: "0988 777 666"))));
            }

            Assert.NotEqual("0988 777 666", Store.Current.Shop.Phone);
            Assert.False(await fixture.WithDbAsync(db => db.ShopSettings.AnyAsync()));
        });
    }

    [Fact]
    public async Task The_form_starts_from_what_the_site_runs_on()
    {
        var page = System.Net.WebUtility.HtmlDecode(await (await OwnerAsync()).PageAsync("/admin/settings"));

        Assert.Contains($"value=\"{Store.Current.Shop.Phone}\"", page);
        Assert.Contains($"value=\"{Store.Current.OrdersPerWindow}\"", page);
    }

    [Fact]
    public async Task A_save_shows_in_the_footer_on_the_next_request_and_the_row_wins_over_the_configuration()
    {
        await RestoringAsync(async () =>
        {
            var owner = await OwnerAsync();

            var response = await SaveAsync(owner, Form(phone: "0988 777 666", email: "xin-chao@cuahang.vn"));

            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.Contains("Đã lưu cài đặt.", await owner.PageAsync(response.Headers.Location!.OriginalString));
            var footer = System.Net.WebUtility.HtmlDecode(await new Visitor(fixture.Client()).PageAsync("/about"));
            Assert.Contains("tel:0988777666", footer);
            Assert.Contains("mailto:xin-chao@cuahang.vn", footer);
            Assert.DoesNotContain("0900 000 001", footer);
            Assert.Equal(1, await fixture.WithDbAsync(db => db.ShopSettings.CountAsync()));
        });
    }

    [Fact]
    public async Task The_saved_number_of_orders_a_window_takes_is_the_one_the_checkout_uses()
    {
        await RestoringAsync(async () =>
        {
            await SaveAsync(await OwnerAsync(), Form(perWindow: "7"));

            using var scope = fixture.Factory.Services.CreateScope();
            Assert.Equal(7, scope.ServiceProvider.GetRequiredService<DeliveryCapacity>().PerWindow);
        });
    }

    [Fact]
    public async Task The_chosen_occasion_shows_its_banner_and_none_removes_it()
    {
        await RestoringAsync(async () =>
        {
            var owner = await OwnerAsync();
            var visitor = new Visitor(fixture.Client());
            var occasion = AdminSettings.Occasions().First().Id;

            await SaveAsync(owner, Form(banner: occasion));
            Assert.Contains($"href=\"/dip/{occasion}\"", await visitor.PageAsync("/"));
            Assert.Contains("season-banner", await visitor.PageAsync("/"));

            await SaveAsync(owner, Form(banner: ""));
            Assert.DoesNotContain("season-banner", await visitor.PageAsync("/"));
        });
    }

    [Fact]
    public async Task After_a_restart_the_saved_row_is_loaded_again()
    {
        await RestoringAsync(async () =>
        {
            await SaveAsync(await OwnerAsync(), Form(phone: "0977 111 222", perWindow: "9"));

            var fresh = new SettingsStore(fixture.Factory.Services.GetRequiredService<IConfiguration>());
            Assert.NotEqual("0977 111 222", fresh.Current.Shop.Phone);   // the configuration alone
            await new SettingsLoader(fixture.Factory.Services.GetRequiredService<IServiceScopeFactory>(), fresh,
                fixture.Factory.Services.GetRequiredService<ILogger<SettingsLoader>>()).StartAsync(CancellationToken.None);

            Assert.Equal(("0977 111 222", 9), (fresh.Current.Shop.Phone, fresh.Current.OrdersPerWindow));
        });
    }

    [Theory]
    [InlineData("phone", "abc")]
    [InlineData("phone", "123")]
    [InlineData("phone", "")]
    [InlineData("email", "khong-co-a-cong")]
    [InlineData("email", "a@b")]
    [InlineData("email", "a b@c.vn")]
    [InlineData("address", "   ")]
    [InlineData("supportHours", "")]
    [InlineData("zaloUrl", "zalo.me/0901234567")]
    [InlineData("zaloUrl", "http://zalo.me/0901234567")]
    [InlineData("zaloUrl", "javascript:alert(1)")]
    [InlineData("bannerOccasion", "no-such-occasion")]
    [InlineData("ordersPerWindow", "0")]
    [InlineData("ordersPerWindow", "-3")]
    [InlineData("ordersPerWindow", "1001")]
    [InlineData("ordersPerWindow", "many")]
    public async Task A_bad_box_gives_a_page_with_the_problem_keeps_the_typing_and_saves_nothing(string box, string value)
    {
        await RestoringAsync(async () =>
        {
            var owner = await OwnerAsync();
            var before = Store.Current;
            var form = Form(address: "Địa chỉ gõ dở");
            form[box] = value;

            var response = await SaveAsync(owner, form);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var page = await owner.TextAsync(response);
            Assert.Contains("Chưa lưu được:", page);
            if (box != "address")
            {
                Assert.Contains("Địa chỉ gõ dở", System.Net.WebUtility.HtmlDecode(page));
            }

            Assert.Same(before, Store.Current);
            Assert.False(await fixture.WithDbAsync(db => db.ShopSettings.AnyAsync()));
        });
    }

    [Fact]
    public async Task Eight_first_saves_at_the_same_moment_leave_one_row_and_no_error()
    {
        await RestoringAsync(async () =>
        {
            var results = await Task.WhenAll(Enumerable.Range(1, 8).Select(async n =>
            {
                using var scope = fixture.Factory.Services.CreateScope();
                var settings = scope.ServiceProvider.GetRequiredService<AdminSettings>();
                return (await settings.SaveAsync(new AdminSettingsForm("0901 234 567", "hello@peekbox.vn", "Địa chỉ", "8:00", "https://zalo.me/1", "", n.ToString()))).Saved;
            }));

            Assert.All(results, Assert.True);
            Assert.Equal(1, await fixture.WithDbAsync(db => db.ShopSettings.CountAsync()));
        });
    }
}
