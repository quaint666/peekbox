using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Peekbox.Web.Data;
using Peekbox.Web.Security.Admin;
using Peekbox.Web.Services;

namespace Peekbox.Tests;

// The season campaigns (wave 4a, reduced from mockup 04): a campaign shows its banner line by itself inside its dates (no switch to turn),
// the campaigns decide the banner once any exists (before that, the configuration's banner goes on), and the last delivery day caps the
// date a customer can pick while it runs. Every test removes its campaigns and puts the store back.
[Collection(DatabaseCollection.Name)]
public class AdminCampaignsTests(PeekboxFixture fixture)
{
    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private SettingsStore Store => fixture.Factory.Services.GetRequiredService<SettingsStore>();

    private static DateOnly Today => TestDates.TodayInVietnam;

    private async Task<Visitor> SignedInAsync(string role = AdminRoles.Manager) =>
        await AdminTestKit.SignedInAsync(fixture, await AdminTestKit.CreateUserAsync(fixture, role));

    private async Task RestoringAsync(Func<Task> test)
    {
        var before = Store.Current;
        try
        {
            await fixture.WithDbAsync(db => db.Campaigns.ExecuteDeleteAsync());
            Store.Replace(new List<Campaign>());
            await test();
        }
        finally
        {
            await fixture.WithDbAsync(db => db.Campaigns.ExecuteDeleteAsync());
            Store.Replace(before);
        }
    }

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd");

    private static Dictionary<string, string> Form(
        string occasion = "tet", string name = "Tết 2027", string banner = "", DateOnly? start = null, DateOnly? end = null, DateOnly? until = null, string accent = "") => new()
    {
        ["occasion"] = occasion, ["name"] = name, ["banner"] = banner, ["start"] = Iso(start ?? Today.AddDays(-1)), ["end"] = Iso(end ?? Today.AddDays(30)),
        ["deliverUntil"] = until is { } u ? Iso(u) : "", ["accent"] = accent,
    };

    private static async Task<HttpResponseMessage> SaveAsync(Visitor visitor, int id, Dictionary<string, string> form)
    {
        await visitor.PageAsync(id == 0 ? "/admin/campaigns?create=true" : $"/admin/campaigns?campaign={id}");
        return await visitor.PostAsync($"/admin/campaigns/{id}/save", form);
    }

    private Task<Campaign> FindAsync(string name) => fixture.WithDbAsync(db => db.Campaigns.AsNoTracking().SingleAsync(c => c.Name == name));

    private async Task<string> HomeAsync() => await new Visitor(fixture.Client()).PageAsync("/");

    [Fact]
    public async Task Staff_cannot_open_or_post_campaigns()
    {
        await RestoringAsync(async () =>
        {
            var staff = await SignedInAsync(AdminRoles.Staff);
            Assert.StartsWith("/admin/denied", AdminTestKit.Where(await staff.GetAsync("/admin/campaigns")));
            await staff.PageAsync("/admin/account");
            Assert.StartsWith("/admin/denied", AdminTestKit.Where(await staff.PostAsync("/admin/campaigns/0/save", Form())));
            Assert.False(await fixture.WithDbAsync(db => db.Campaigns.AnyAsync()));
        });
    }

    [Fact]
    public async Task A_running_campaign_shows_its_banner_with_its_line_and_accent_and_the_occasions_chip()
    {
        await RestoringAsync(async () =>
        {
            var owner = await SignedInAsync();
            await SaveAsync(owner, 0, Form("valentine", "Valentine 2027", banner: "Dải thông báo riêng của chiến dịch", accent: "christmas"));

            var home = await HomeAsync();

            Assert.Contains("season-banner season-banner--christmas", home);
            Assert.Contains("Dải thông báo riêng của chiến dịch", home);
            Assert.Contains("Ngày Valentine:", home);
            Assert.Contains("season-banner__go\" href=\"/dip/valentine\"", home);
        });
    }

    [Fact]
    public async Task An_empty_line_and_accent_use_the_occasions_own()
    {
        await RestoringAsync(async () =>
        {
            await SaveAsync(await SignedInAsync(), 0, Form("20-11", "20/11 năm nay"));

            var campaign = await FindAsync("20/11 năm nay");
            Assert.Equal(("teachers", "gửi lời tri ân đến thầy cô bằng một hộp quà nhỏ chu đáo"), (campaign.Accent, campaign.BannerText));
            Assert.Contains("season-banner--teachers", await HomeAsync());
        });
    }

    [Fact]
    public async Task An_upcoming_and_a_finished_campaign_show_no_banner_and_the_list_says_which_is_which()
    {
        await RestoringAsync(async () =>
        {
            var owner = await SignedInAsync();
            await SaveAsync(owner, 0, Form(name: "Sắp tới một", start: Today.AddDays(5), end: Today.AddDays(9)));
            await SaveAsync(owner, 0, Form(name: "Đã qua hai", start: Today.AddDays(-9), end: Today.AddDays(-5)));
            await SaveAsync(owner, 0, Form(name: "Đang chạy ba", occasion: "giang-sinh", start: Today, end: Today));

            var list = await owner.PageAsync("/admin/campaigns");
            string StateOf(string name)
            {
                var from = list.IndexOf(">" + name + "</a>", StringComparison.Ordinal);
                var cell = list[from..list.IndexOf("</tr>", from, StringComparison.Ordinal)];
                return new[] { "Sắp tới", "Đã kết thúc", "Đang chạy" }.Single(label => cell.Contains(label));
            }

            Assert.Equal("Sắp tới", StateOf("Sắp tới một"));
            Assert.Equal("Đã kết thúc", StateOf("Đã qua hai"));
            Assert.Equal("Đang chạy", StateOf("Đang chạy ba"));
            Assert.Contains("season-banner__go\" href=\"/dip/giang-sinh\"", await HomeAsync());   // only the running one

            await fixture.WithDbAsync(db => db.Campaigns.Where(c => c.Name == "Đang chạy ba").ExecuteDeleteAsync());
            Store.Replace(await fixture.WithDbAsync(db => db.Campaigns.AsNoTracking().ToListAsync()));
            Assert.DoesNotContain("season-banner", await HomeAsync());   // campaigns exist, none running: no banner
        });
    }

    [Fact]
    public async Task Two_running_campaigns_show_the_one_that_started_last()
    {
        await RestoringAsync(async () =>
        {
            var owner = await SignedInAsync();
            await SaveAsync(owner, 0, Form("tet", "Cũ hơn", start: Today.AddDays(-10), end: Today.AddDays(10)));
            await SaveAsync(owner, 0, Form("giang-sinh", "Mới hơn", start: Today.AddDays(-2), end: Today.AddDays(10)));

            Assert.Contains("season-banner__go\" href=\"/dip/giang-sinh\"", await HomeAsync());
                });
    }

    [Fact]
    public async Task With_no_campaign_at_all_the_banner_of_the_configuration_goes_on()
    {
        await RestoringAsync(async () =>
        {
            var configured = Store.Current.Banner;
            Assert.Equal(configured?.OccasionId, Store.BannerOn(Today)?.OccasionId);
            await SaveAsync(await SignedInAsync(), 0, Form(start: Today.AddDays(5), end: Today.AddDays(9)));
            Assert.Null(Store.BannerOn(Today));   // a campaign exists, so the campaigns decide
        });
    }

    // ---- the last delivery day ----

    private BuilderLimits LimitsWith(string utc, params Campaign[] campaigns)
    {
        var store = new SettingsStore(fixture.Factory.Services.GetRequiredService<IConfiguration>());
        store.Replace(campaigns);
        return new BuilderLimits(new FixedClock(DateTimeOffset.Parse(utc)), store);
    }

    private static Campaign Camp(DateOnly start, DateOnly end, DateOnly? until) =>
        new() { Id = 1, OccasionId = "tet", Name = "x", BannerText = "x", StartDate = start, EndDate = end, DeliverUntil = until, Accent = "tet" };

    [Fact]
    public void The_last_delivery_day_is_capped_while_the_campaign_runs_and_never_before_the_first_day()
    {
        var today = new DateOnly(2027, 3, 10);
        var running = LimitsWith("2027-03-10T03:00:00Z", Camp(today.AddDays(-1), today.AddDays(5), today.AddDays(20)));
        Assert.Equal(today.AddDays(20), running.Latest);

        var over = LimitsWith("2027-03-10T03:00:00Z", Camp(today.AddDays(-9), today.AddDays(-1), today.AddDays(20)));
        Assert.Equal(today.AddYears(1), over.Latest);

        var noCap = LimitsWith("2027-03-10T03:00:00Z", Camp(today.AddDays(-1), today.AddDays(5), null));
        Assert.Equal(today.AddYears(1), noCap.Latest);

        var tooEarly = LimitsWith("2027-03-10T03:00:00Z", Camp(today.AddDays(-1), today.AddDays(5), today));   // before tomorrow: ignored
        Assert.Equal(today.AddYears(1), tooEarly.Latest);

        var farther = LimitsWith("2027-03-10T03:00:00Z", Camp(today.AddDays(-1), today.AddDays(5), today.AddYears(3)));
        Assert.Equal(today.AddYears(1), farther.Latest);
    }

    [Fact]
    public async Task A_date_after_the_last_delivery_day_is_too_late_in_the_builder()
    {
        await RestoringAsync(async () =>
        {
            await SaveAsync(await SignedInAsync(), 0, Form(start: Today.AddDays(-1), end: Today.AddDays(30), until: Today.AddDays(20)));
            using var scope = fixture.Factory.Services.CreateScope();
            var limits = scope.ServiceProvider.GetRequiredService<BuilderLimits>();

            Assert.Equal(Today.AddDays(20), limits.Latest);
            Assert.Equal(DateProblem.None, limits.ParseDate(Iso(Today.AddDays(20)), out _));
            Assert.Equal(DateProblem.TooLate, limits.ParseDate(Iso(Today.AddDays(21)), out _));
        });
    }

    // ---- the form ----

    [Fact]
    public async Task A_campaign_is_made_changed_and_deleted_and_the_site_follows_each_step_and_each_is_logged()
    {
        await RestoringAsync(async () =>
        {
            var name = await AdminTestKit.CreateUserAsync(fixture, AdminRoles.Manager);
            var owner = await AdminTestKit.SignedInAsync(fixture, name);
            var made = await SaveAsync(owner, 0, Form(name: "Một chiến dịch"));
            Assert.Equal(HttpStatusCode.Redirect, made.StatusCode);
            var id = (await FindAsync("Một chiến dịch")).Id;
            Assert.Contains("season-banner", await HomeAsync());

            var changed = await SaveAsync(owner, id, Form("giang-sinh", "Một chiến dịch", start: Today.AddDays(3), end: Today.AddDays(8)));
            Assert.Equal(HttpStatusCode.Redirect, changed.StatusCode);
            Assert.DoesNotContain("season-banner", await HomeAsync());   // moved to the future

            await owner.PostAsync($"/admin/campaigns/{id}/delete", new());
            Assert.False(await fixture.WithDbAsync(db => db.Campaigns.AnyAsync()));
            var actions = await fixture.WithDbAsync(db => db.AdminAudit.AsNoTracking().Where(e => e.UserName == name).OrderBy(e => e.Id).Select(e => e.Action).ToListAsync());
            Assert.Equal([AuditActions.CampaignSave, AuditActions.CampaignSave, AuditActions.CampaignDelete], actions);
        });
    }

    [Theory]
    [InlineData("occasion", "no-such")]
    [InlineData("occasion", "")]
    [InlineData("name", "  ")]
    [InlineData("accent", "rainbow")]
    [InlineData("start", "")]
    [InlineData("start", "2027-02-31")]
    [InlineData("end", "x")]
    public async Task A_bad_box_gives_a_page_with_the_problem_and_saves_nothing(string box, string value)
    {
        await RestoringAsync(async () =>
        {
            var visitor = await SignedInAsync();
            var form = Form();
            form[box] = value;

            var response = await SaveAsync(visitor, 0, form);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains("Chưa lưu được:", await visitor.TextAsync(response));
            Assert.False(await fixture.WithDbAsync(db => db.Campaigns.AnyAsync()));
        });
    }

    [Fact]
    public async Task An_end_before_the_start_and_a_last_delivery_day_before_the_start_are_refused_and_a_long_line_too()
    {
        await RestoringAsync(async () =>
        {
            var visitor = await SignedInAsync();

            Assert.Contains("không được trước ngày bắt đầu", await visitor.TextAsync(await SaveAsync(visitor, 0, Form(start: Today.AddDays(5), end: Today.AddDays(2)))));
            Assert.Contains("không được trước ngày bắt đầu", await visitor.TextAsync(await SaveAsync(visitor, 0, Form(start: Today.AddDays(5), end: Today.AddDays(9), until: Today.AddDays(1)))));
            Assert.Contains("tối đa 200", await visitor.TextAsync(await SaveAsync(visitor, 0, Form(banner: new string('x', 201)))));
            Assert.False(await fixture.WithDbAsync(db => db.Campaigns.AnyAsync()));
        });
    }

    [Fact]
    public async Task A_banner_line_with_markup_is_shown_as_text_and_a_missing_campaign_is_a_notice()
    {
        await RestoringAsync(async () =>
        {
            var visitor = await SignedInAsync();
            await SaveAsync(visitor, 0, Form(banner: "<script>alert(1)</script>"));

            var raw = await (await visitor.GetAsync("/")).Content.ReadAsStringAsync();
            Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", raw);
            Assert.DoesNotContain("<script>alert(1)</script>", raw);

            var missing = await SaveAsync(visitor, 999_999_999, Form());
            Assert.Contains("Không tìm thấy chiến dịch", await visitor.PageAsync(missing.Headers.Location!.OriginalString));
            var gone = await visitor.PostAsync("/admin/campaigns/999999999/delete", new());
            Assert.Contains("Không tìm thấy chiến dịch", await visitor.PageAsync(gone.Headers.Location!.OriginalString));
        });
    }

    [Fact]
    public async Task After_a_restart_the_saved_campaigns_are_loaded_again()
    {
        await RestoringAsync(async () =>
        {
            await SaveAsync(await SignedInAsync(), 0, Form(name: "Sau khi khởi động lại", until: Today.AddDays(40)));

            var fresh = new SettingsStore(fixture.Factory.Services.GetRequiredService<IConfiguration>());
            await new SettingsLoader(fixture.Factory.Services.GetRequiredService<IServiceScopeFactory>(), fresh,
                fixture.Factory.Services.GetRequiredService<Microsoft.Extensions.Logging.ILogger<SettingsLoader>>()).StartAsync(CancellationToken.None);

            var campaign = Assert.Single(fresh.Current.Campaigns);
            Assert.Equal(("Sau khi khởi động lại", Today.AddDays(40)), (campaign.Name, campaign.DeliverUntil));
        });
    }
}
