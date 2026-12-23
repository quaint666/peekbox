using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Peekbox.Web.Data;
using Peekbox.Web.Security.Admin;
using Peekbox.Web.Services;

namespace Peekbox.Tests;

// The 2-step code of the admin (wave 4c, Owner only). The code itself against the RFC 6238 test vectors, the key that encrypts the secrets, and
// the whole way through HTTP: turning it on with a key typed into an app, the second step of the sign-in, a code that works once, recovery codes,
// the lock after 5 wrong tries (a password step in between does not clear the count), turning it off, and an Owner turning off another's.
[Collection(DatabaseCollection.Name)]
public class TotpTests(PeekboxFixture fixture)
{
    // ---- the code (RFC 6238, appendix B, SHA-1: the 8-digit values end in these six digits) ----

    private static readonly byte[] RfcSecret = "12345678901234567890"u8.ToArray();

    [Theory]
    [InlineData(59L, "287082")]
    [InlineData(1111111109L, "081804")]
    [InlineData(1111111111L, "050471")]
    [InlineData(1234567890L, "005924")]
    [InlineData(2000000000L, "279037")]
    [InlineData(20000000000L, "353130")]
    public void The_code_is_the_one_the_rfc_gives_for_that_moment(long unixSeconds, string expected)
    {
        Assert.Equal(expected, Totp.Code(RfcSecret, unixSeconds / 30));
    }

    [Fact]
    public void A_code_matches_in_its_own_step_and_the_step_either_side_and_not_two_away()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1111111111);
        var step = Totp.StepOf(now);

        Assert.Equal(step, Totp.Match(RfcSecret, Totp.Code(RfcSecret, step), now));
        Assert.Equal(step - 1, Totp.Match(RfcSecret, Totp.Code(RfcSecret, step - 1), now));
        Assert.Equal(step + 1, Totp.Match(RfcSecret, Totp.Code(RfcSecret, step + 1), now));
        Assert.Null(Totp.Match(RfcSecret, Totp.Code(RfcSecret, step - 2), now));
        Assert.Null(Totp.Match(RfcSecret, Totp.Code(RfcSecret, step + 2), now));
    }

    [Theory]
    [InlineData("")]
    [InlineData("12345")]
    [InlineData("1234567")]
    [InlineData("12345a")]
    [InlineData("１２３４５６")]
    [InlineData("000000")]
    public void A_typed_code_that_is_not_six_digits_or_is_wrong_matches_nothing(string typed)
    {
        Assert.Null(Totp.Match(RfcSecret, typed, DateTimeOffset.FromUnixTimeSeconds(59)));
    }

    [Fact]
    public void Spaces_and_a_dash_in_a_typed_code_are_ignored()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(59);
        var code = Totp.Code(RfcSecret, Totp.StepOf(now));

        Assert.NotNull(Totp.Match(RfcSecret, code[..3] + " " + code[3..], now));
        Assert.NotNull(Totp.Match(RfcSecret, code[..3] + "-" + code[3..], now));
    }

    [Theory]
    [InlineData("f", "MY")]
    [InlineData("fo", "MZXQ")]
    [InlineData("foo", "MZXW6")]
    [InlineData("foob", "MZXW6YQ")]
    [InlineData("fooba", "MZXW6YTB")]
    [InlineData("foobar", "MZXW6YTBOI")]
    public void Base32_is_the_one_of_rfc_4648_without_padding(string text, string expected)
    {
        Assert.Equal(expected, Totp.Base32(Encoding.ASCII.GetBytes(text), grouped: false));
    }

    [Fact]
    public void The_key_is_written_in_groups_of_four_and_the_address_carries_the_app_settings()
    {
        Assert.Equal("MZXW 6YTB OI", Totp.Base32("foobar"u8.ToArray()));

        var uri = Totp.Uri("Peekbox", "peekbox-owner", "foobar"u8.ToArray());

        Assert.Equal("otpauth://totp/Peekbox:peekbox-owner?secret=MZXW6YTBOI&issuer=Peekbox&digits=6&period=30", uri);
    }

    // ---- the key that encrypts the secrets ----

    private static string KeyText() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    private static IConfiguration Config(string? key) => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Admin:TotpKey"] = key }).Build();

    [Fact]
    public void No_key_means_off_and_a_good_key_means_available()
    {
        Assert.False(TotpSettings.FromConfiguration(Config(null)).Available);
        Assert.False(TotpSettings.FromConfiguration(Config("  ")).Available);
        Assert.True(TotpSettings.FromConfiguration(Config(KeyText())).Available);
    }

    [Theory]
    [InlineData("not base64 !!")]
    [InlineData("QUJD")]                                     // 3 bytes
    [InlineData("QUJDREVGR0hJSktMTU5PUFFSU1RVVldYWVo=")]   // 26 bytes
    public void A_wrong_key_stops_the_site_and_the_message_names_the_setting_and_never_the_value(string value)
    {
        var error = Assert.Throws<InvalidOperationException>(() => TotpSettings.FromConfiguration(Config(value)));

        Assert.Contains("Admin:TotpKey", error.Message);
        Assert.DoesNotContain(value, error.Message);
    }

    [Fact]
    public void A_secret_is_encrypted_for_one_person_and_only_that_person_reads_it_back()
    {
        var settings = TotpSettings.FromConfiguration(Config(KeyText()));
        var secret = Totp.NewSecret();

        var stored = settings.Encrypt(secret, 7);

        Assert.Equal(secret, settings.Decrypt(stored, 7));
        Assert.Null(settings.Decrypt(stored, 8));                                       // copied to another account's row
        Assert.NotEqual(stored, settings.Encrypt(secret, 7));                             // a new nonce each time
        Assert.DoesNotContain(Convert.ToBase64String(secret), stored);
        var tampered = Convert.FromBase64String(stored);
        tampered[^1] ^= 1;
        Assert.Null(settings.Decrypt(Convert.ToBase64String(tampered), 7));
        Assert.Null(TotpSettings.FromConfiguration(Config(KeyText())).Decrypt(stored, 7));   // another key
        Assert.Null(settings.Decrypt("", 7));
        Assert.Null(settings.Decrypt("not base64 !!", 7));
        Assert.Null(TotpSettings.Off.Decrypt(stored, 7));
    }

    // ---- through HTTP ----

    private WebApplicationFactory<Program> WithKey() => fixture.Factory.WithWebHostBuilder(b => b.UseSetting("Admin:TotpKey", KeyText()));

    private static byte[] FromBase32(string text)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var bits = 0;
        var buffer = 0;
        var bytes = new List<byte>();
        foreach (var c in text.Where(c => c != ' '))
        {
            buffer = (buffer << 5) | alphabet.IndexOf(c);
            bits += 5;
            if (bits >= 8)
            {
                bytes.Add((byte)((buffer >> (bits - 8)) & 0xFF));
                bits -= 8;
            }
        }

        return [.. bytes];
    }

    private sealed record Owner(string UserName, int Id);

    private async Task<Owner> NewOwnerAsync(string role = AdminRoles.Owner)
    {
        var name = await AdminTestKit.CreateUserAsync(fixture, role);
        return new Owner(name, await fixture.WithDbAsync(db => db.Users.Where(u => u.UserName == name).Select(u => u.Id).SingleAsync()));
    }

    // Turns the code on for the owner through the real pages, and gives the secret the app would hold and the recovery codes shown.
    private async Task<(byte[] Secret, List<string> Codes, Visitor Session)> EnableAsync(WebApplicationFactory<Program> factory, Owner owner)
    {
        var visitor = await AdminTestKit.SignedInAsync(fixture, owner.UserName, client: fixture.Client(factory));
        var setup = await visitor.PageAsync("/admin/account/2fa");
        var key = Regex.Match(setup, @"Khóa thiết lập: <strong class=""admin-key"" translate=""no"">([^<]+)</strong>").Groups[1].Value;
        var blob = Regex.Match(setup, @"name=""blob"" value=""([^""]+)""").Groups[1].Value;
        var secret = FromBase32(key);
        var response = await visitor.PostAsync("/admin/account/2fa/enable", new() { ["blob"] = blob, ["code"] = Totp.Code(secret, Totp.StepOf(TestClock.Instance.GetUtcNow())) });
        var page = await visitor.TextAsync(response);
        Assert.Contains("Đã bật xác thực 2 bước", page);
        return (secret, Regex.Matches(page, @"<li class=""admin-key"">([A-Z2-9]{5}-[A-Z2-9]{5})</li>").Select(m => m.Groups[1].Value).ToList(), visitor);
    }

    private Task AllowAnotherCodeAsync(Owner owner) =>
        fixture.WithDbAsync(db => db.Users.Where(u => u.Id == owner.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.TotpLastStep, 0L)));

    private static string NextCode(byte[] secret) => Totp.Code(secret, Totp.StepOf(TestClock.Instance.GetUtcNow()));

    private async Task<(Visitor Visitor, string Pending)> PasswordStepAsync(WebApplicationFactory<Program> factory, Owner owner, string password = AdminTestKit.Password)
    {
        var visitor = new Visitor(fixture.Client(factory));
        await visitor.PageAsync("/admin/login");
        var response = await visitor.PostAsync("/admin/login", new() { ["userName"] = owner.UserName, ["password"] = password, ["returnUrl"] = "" });
        var page = await visitor.TextAsync(response);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Xác thực 2 bước", page);
        return (visitor, Regex.Match(page, @"name=""pending"" value=""([^""]+)""").Groups[1].Value);
    }

    [Fact]
    public async Task Without_a_key_the_owners_card_says_so_and_nobody_else_sees_the_option()
    {
        var owner = await NewOwnerAsync();
        var manager = await NewOwnerAsync(AdminRoles.Manager);

        var ownerPage = await (await AdminTestKit.SignedInAsync(fixture, owner.UserName)).PageAsync("/admin/account");
        var managerPage = await (await AdminTestKit.SignedInAsync(fixture, manager.UserName)).PageAsync("/admin/account");

        Assert.Contains("máy chủ chưa có khóa mã hóa", ownerPage);
        Assert.DoesNotContain("Bật xác thực 2 bước</a>", ownerPage);
        Assert.Contains("dành cho chủ cửa hàng", managerPage);
    }

    [Fact]
    public async Task Staff_and_managers_cannot_open_the_setup_or_post_to_it()
    {
        await using var factory = WithKey();
        foreach (var role in new[] { AdminRoles.Manager, AdminRoles.Staff })
        {
            var person = await NewOwnerAsync(role);
            var visitor = await AdminTestKit.SignedInAsync(fixture, person.UserName, client: fixture.Client(factory));
            Assert.StartsWith("/admin/denied", AdminTestKit.Where(await visitor.GetAsync("/admin/account/2fa")));
            await visitor.PageAsync("/admin/account");
            Assert.StartsWith("/admin/denied", AdminTestKit.Where(await visitor.PostAsync("/admin/account/2fa/enable", new() { ["blob"] = "x", ["code"] = "123456" })));
            Assert.StartsWith("/admin/denied", AdminTestKit.Where(await visitor.PostAsync("/admin/account/2fa/disable", new() { ["password"] = "x", ["code"] = "123456" })));
        }
    }

    [Fact]
    public async Task Turning_it_on_stores_an_encrypted_secret_ten_hashed_recovery_codes_and_a_line_in_the_log_and_shows_the_codes_once()
    {
        await using var factory = WithKey();
        var owner = await NewOwnerAsync();

        var (secret, codes, again) = await EnableAsync(factory, owner);

        Assert.Equal(10, codes.Count);
        Assert.Equal(10, codes.Distinct().Count());
        var user = await fixture.WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == owner.Id));
        Assert.NotNull(user.TotpEnabledAt);
        Assert.DoesNotContain(Convert.ToBase64String(secret), user.TotpSecret!);
        var hashes = await fixture.WithDbAsync(db => db.AdminRecoveryCodes.AsNoTracking().Where(c => c.UserId == owner.Id).Select(c => c.CodeHash).ToListAsync());
        Assert.Equal(codes.Select(AdminTotp.Hash).Order(), hashes.Order());
        Assert.DoesNotContain(hashes, h => codes.Any(c => h.Contains(c.Replace("-", ""), StringComparison.OrdinalIgnoreCase)));
        var line = await fixture.WithDbAsync(db => db.AdminAudit.AsNoTracking().SingleAsync(e => e.UserName == owner.UserName));
        Assert.Equal((AuditActions.TotpChange, "bật xác thực 2 bước"), (line.Action, line.Summary));

        Assert.Contains("Đang bật từ", await again.PageAsync("/admin/account"));
        Assert.Contains("Còn 10 mã khôi phục", await again.PageAsync("/admin/account"));
        Assert.DoesNotContain(codes[0], await again.PageAsync("/admin/account"));
    }

    [Fact]
    public async Task A_wrong_first_code_keeps_the_same_key_on_the_page_and_stores_nothing_and_another_persons_setup_is_refused()
    {
        await using var factory = WithKey();
        var owner = await NewOwnerAsync();
        var other = await NewOwnerAsync();
        var visitor = await AdminTestKit.SignedInAsync(fixture, owner.UserName, client: fixture.Client(factory));
        var setup = await visitor.PageAsync("/admin/account/2fa");
        var key = Regex.Match(setup, @"Khóa thiết lập: <strong class=""admin-key"" translate=""no"">([^<]+)</strong>").Groups[1].Value;
        var blob = Regex.Match(setup, @"name=""blob"" value=""([^""]+)""").Groups[1].Value;

        var wrong = await visitor.TextAsync(await visitor.PostAsync("/admin/account/2fa/enable", new() { ["blob"] = blob, ["code"] = "000000" }));

        Assert.Contains("Mã chưa đúng", wrong);
        Assert.Contains(key, wrong);
        Assert.Null((await fixture.WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == owner.Id))).TotpEnabledAt);

        var stranger = await AdminTestKit.SignedInAsync(fixture, other.UserName, client: fixture.Client(factory));
        await stranger.PageAsync("/admin/account/2fa");
        var theirs = await stranger.PostAsync("/admin/account/2fa/enable", new() { ["blob"] = blob, ["code"] = Totp.Code(FromBase32(key), Totp.StepOf(TestClock.Instance.GetUtcNow())) });
        Assert.Equal("/admin/account/2fa", AdminTestKit.Where(theirs));
        Assert.Null((await fixture.WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == other.Id))).TotpEnabledAt);
    }

    [Fact]
    public async Task With_it_on_the_password_alone_does_not_sign_in_and_the_right_code_does()
    {
        await using var factory = WithKey();
        var owner = await NewOwnerAsync();
        var (secret, _, _) = await EnableAsync(factory, owner);
        await AllowAnotherCodeAsync(owner);
        var (visitor, pending) = await PasswordStepAsync(factory, owner);

        Assert.StartsWith("/admin/login", AdminTestKit.Where(await visitor.GetAsync("/admin/orders")));   // not signed in yet

        var response = await visitor.PostAsync("/admin/login/code", new() { ["pending"] = pending, ["code"] = NextCode(secret) });

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/admin/orders", AdminTestKit.Where(response));
        Assert.Equal(HttpStatusCode.OK, (await visitor.GetAsync("/admin/orders")).StatusCode);
    }

    [Fact]
    public async Task A_wrong_code_is_refused_with_the_same_page_and_a_code_that_was_used_cannot_be_used_again()
    {
        await using var factory = WithKey();
        var owner = await NewOwnerAsync();
        var (secret, _, _) = await EnableAsync(factory, owner);
        await AllowAnotherCodeAsync(owner);
        var (visitor, pending) = await PasswordStepAsync(factory, owner);

        var wrong = await visitor.PostAsync("/admin/login/code", new() { ["pending"] = pending, ["code"] = "000000" });
        Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
        Assert.Contains("Mã chưa đúng hoặc đã dùng rồi", await visitor.TextAsync(wrong));
        Assert.StartsWith("/admin/login", AdminTestKit.Where(await visitor.GetAsync("/admin/orders")));

        var good = NextCode(secret);
        var again = await PasswordStepAsync(factory, owner);
        Assert.Equal(HttpStatusCode.Redirect, (await again.Visitor.PostAsync("/admin/login/code", new() { ["pending"] = again.Pending, ["code"] = good })).StatusCode);

        var replay = await PasswordStepAsync(factory, owner);
        var refused = await replay.Visitor.PostAsync("/admin/login/code", new() { ["pending"] = replay.Pending, ["code"] = good });
        Assert.Equal(HttpStatusCode.OK, refused.StatusCode);   // the same code, the same step: used already
        Assert.StartsWith("/admin/login", AdminTestKit.Where(await replay.Visitor.GetAsync("/admin/orders")));
    }

    [Fact]
    public async Task A_recovery_code_signs_in_once_and_then_does_not_work_and_the_count_goes_down()
    {
        await using var factory = WithKey();
        var owner = await NewOwnerAsync();
        var (_, codes, _) = await EnableAsync(factory, owner);

        var first = await PasswordStepAsync(factory, owner);
        var ok = await first.Visitor.PostAsync("/admin/login/code", new() { ["pending"] = first.Pending, ["code"] = codes[0].ToLowerInvariant() });   // case does not matter
        Assert.Equal(HttpStatusCode.Redirect, ok.StatusCode);
        Assert.Contains("Còn 9 mã khôi phục", await first.Visitor.PageAsync("/admin/account"));

        var second = await PasswordStepAsync(factory, owner);
        var again = await second.Visitor.PostAsync("/admin/login/code", new() { ["pending"] = second.Pending, ["code"] = codes[0] });
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.StartsWith("/admin/login", AdminTestKit.Where(await second.Visitor.GetAsync("/admin/orders")));
    }

    [Fact]
    public async Task Five_wrong_codes_lock_the_account_and_a_good_password_between_them_does_not_clear_the_count()
    {
        await using var factory = WithKey();
        var owner = await NewOwnerAsync();
        var (secret, _, _) = await EnableAsync(factory, owner);
        await AllowAnotherCodeAsync(owner);
        var (visitor, pending) = await PasswordStepAsync(factory, owner);

        for (var n = 0; n < 3; n++)
        {
            Assert.Contains("Mã chưa đúng", await visitor.TextAsync(await visitor.PostAsync("/admin/login/code", new() { ["pending"] = pending, ["code"] = "000000" })));
        }

        var second = await PasswordStepAsync(factory, owner);   // the right password again: it must not give the tries back
        Assert.Contains("Mã chưa đúng", await second.Visitor.TextAsync(await second.Visitor.PostAsync("/admin/login/code", new() { ["pending"] = second.Pending, ["code"] = "000000" })));
        var fifth = await second.Visitor.TextAsync(await second.Visitor.PostAsync("/admin/login/code", new() { ["pending"] = second.Pending, ["code"] = "000000" }));

        Assert.Contains("Đã nhập sai 5 lần", fifth);
        var locked = await PasswordStepAsyncLocked(factory, owner);
        Assert.Contains("Đã nhập sai 5 lần", locked);
        _ = secret;
    }

    [Fact]
    public async Task Five_wrong_tries_to_turn_it_off_lock_the_account_and_end_that_session_for_good()
    {
        await using var factory = WithKey();
        var owner = await NewOwnerAsync();
        var (_, _, session) = await EnableAsync(factory, owner);
        await session.PageAsync("/admin/account");

        for (var n = 0; n < 5; n++)
        {
            await session.PostAsync("/admin/account/2fa/disable", new() { ["password"] = "not-the-password", ["code"] = "000000" });
        }

        var user = await fixture.WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == owner.Id));
        Assert.True(user.LockoutEnd > TestClock.Instance.GetUtcNow());
        Assert.NotNull(user.TotpEnabledAt);
        await fixture.WithDbAsync(db => db.Users.Where(u => u.Id == owner.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.LockoutEnd, (DateTimeOffset?)null)));
        Assert.StartsWith("/admin/login", AdminTestKit.Where(await session.GetAsync("/admin/account")));
    }

    [Fact]
    public async Task While_the_account_is_locked_turning_it_off_says_so_and_the_session_stays()
    {
        await using var factory = WithKey();
        var owner = await NewOwnerAsync();
        var (secret, _, session) = await EnableAsync(factory, owner);
        await AllowAnotherCodeAsync(owner);
        await session.PageAsync("/admin/account");
        await fixture.WithDbAsync(db => db.Users.Where(u => u.Id == owner.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.LockoutEnd, TestClock.Instance.GetUtcNow().AddMinutes(10))));

        await session.PostAsync("/admin/account/2fa/disable", new() { ["password"] = AdminTestKit.Password, ["code"] = NextCode(secret) });

        Assert.Contains("Tài khoản đang bị khóa tạm thời", WebUtility.HtmlDecode(await session.PageAsync("/admin/account")));
        Assert.NotNull((await fixture.WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == owner.Id))).TotpEnabledAt);
    }

    private async Task<string> PasswordStepAsyncLocked(WebApplicationFactory<Program> factory, Owner owner)
    {
        var visitor = new Visitor(fixture.Client(factory));
        await visitor.PageAsync("/admin/login");
        return await visitor.TextAsync(await visitor.PostAsync("/admin/login", new() { ["userName"] = owner.UserName, ["password"] = AdminTestKit.Password, ["returnUrl"] = "" }));
    }

    [Fact]
    public async Task A_good_complete_sign_in_clears_the_count_of_wrong_codes()
    {
        await using var factory = WithKey();
        var owner = await NewOwnerAsync();
        var (secret, _, _) = await EnableAsync(factory, owner);
        await AllowAnotherCodeAsync(owner);
        var (visitor, pending) = await PasswordStepAsync(factory, owner);
        await visitor.PostAsync("/admin/login/code", new() { ["pending"] = pending, ["code"] = "000000" });
        Assert.Equal(1, (await fixture.WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == owner.Id))).AccessFailedCount);

        var again = await PasswordStepAsync(factory, owner);
        await again.Visitor.PostAsync("/admin/login/code", new() { ["pending"] = again.Pending, ["code"] = NextCode(secret) });

        Assert.Equal(0, (await fixture.WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == owner.Id))).AccessFailedCount);
    }

    [Theory]
    [InlineData("tampered")]
    [InlineData("empty")]
    [InlineData("after-password-change")]
    public async Task A_pending_box_that_is_changed_missing_or_older_than_a_new_password_sends_the_person_back_to_the_login(string what)
    {
        await using var factory = WithKey();
        var owner = await NewOwnerAsync();
        var (secret, _, _) = await EnableAsync(factory, owner);
        await AllowAnotherCodeAsync(owner);
        var (visitor, pending) = await PasswordStepAsync(factory, owner);
        var box = what switch
        {
            "tampered" => pending[..^3] + "AAA",
            "empty" => "",
            _ => pending,
        };
        if (what == "after-password-change")
        {
            await fixture.WithDbAsync(db => db.Users.Where(u => u.Id == owner.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.SecurityStamp, Guid.NewGuid().ToString())));
        }

        var response = await visitor.PostAsync("/admin/login/code", new() { ["pending"] = box, ["code"] = NextCode(secret) });

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.StartsWith("/admin/login", AdminTestKit.Where(response));
        Assert.StartsWith("/admin/login", AdminTestKit.Where(await visitor.GetAsync("/admin/orders")));
    }

    [Fact]
    public async Task A_person_with_it_on_cannot_sign_in_at_all_when_the_server_has_no_key_and_is_told_why()
    {
        await using var factory = WithKey();
        var owner = await NewOwnerAsync();
        await EnableAsync(factory, owner);

        var visitor = new Visitor(fixture.Client());   // the ordinary app: no key
        await visitor.PageAsync("/admin/login");
        var response = await visitor.PostAsync("/admin/login", new() { ["userName"] = owner.UserName, ["password"] = AdminTestKit.Password, ["returnUrl"] = "" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("chưa có khóa cấu hình", await visitor.TextAsync(response));
        Assert.StartsWith("/admin/login", AdminTestKit.Where(await visitor.GetAsync("/admin/orders")));
    }

    [Fact]
    public async Task The_same_code_sent_six_times_at_once_passes_once_and_so_does_a_recovery_code()
    {
        await using var factory = WithKey();
        var owner = await NewOwnerAsync();
        var (secret, codes, _) = await EnableAsync(factory, owner);
        await AllowAnotherCodeAsync(owner);
        var user = await fixture.WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == owner.Id));

        async Task<bool[]> TryAsync(string typed)
        {
            return await Task.WhenAll(Enumerable.Range(0, 6).Select(async _ =>
            {
                using var scope = factory.Services.CreateScope();
                return await scope.ServiceProvider.GetRequiredService<AdminTotp>().VerifyAsync(user, typed);
            }));
        }

        Assert.Equal(1, (await TryAsync(NextCode(secret))).Count(ok => ok));
        Assert.Equal(1, (await TryAsync(codes[1])).Count(ok => ok));
    }

    [Fact]
    public async Task Turning_it_off_needs_the_password_and_a_code_and_a_wrong_try_changes_nothing()
    {
        await using var factory = WithKey();
        var owner = await NewOwnerAsync();
        var (secret, codes, visitor) = await EnableAsync(factory, owner);
        await AllowAnotherCodeAsync(owner);
        await visitor.PageAsync("/admin/account");

        var wrongPassword = await visitor.PostAsync("/admin/account/2fa/disable", new() { ["password"] = "not-the-password-1", ["code"] = NextCode(secret) });
        Assert.Contains("chưa tắt được", await visitor.PageAsync(wrongPassword.Headers.Location!.OriginalString));
        var wrongCode = await visitor.PostAsync("/admin/account/2fa/disable", new() { ["password"] = AdminTestKit.Password, ["code"] = "000000" });
        Assert.Contains("chưa tắt được", await visitor.PageAsync(wrongCode.Headers.Location!.OriginalString));
        Assert.NotNull((await fixture.WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == owner.Id))).TotpEnabledAt);

        var off = await visitor.PostAsync("/admin/account/2fa/disable", new() { ["password"] = AdminTestKit.Password, ["code"] = codes[2] });   // a recovery code works too

        Assert.Contains("Đã tắt xác thực 2 bước.", await visitor.PageAsync(off.Headers.Location!.OriginalString));
        var user = await fixture.WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == owner.Id));
        Assert.Equal((null, null, 0L), (user.TotpSecret, user.TotpEnabledAt, user.TotpLastStep));
        Assert.Equal(0, await fixture.WithDbAsync(db => db.AdminRecoveryCodes.CountAsync(c => c.UserId == owner.Id)));
        await AdminTestKit.SignedInAsync(fixture, owner.UserName, client: fixture.Client(factory));   // signs in with the password alone again
    }

    [Fact]
    public async Task An_owner_turns_off_another_persons_code_and_it_is_logged_and_a_manager_cannot()
    {
        await using var factory = WithKey();
        var target = await NewOwnerAsync();
        await EnableAsync(factory, target);
        var actingName = await AdminTestKit.CreateUserAsync(fixture, AdminRoles.Owner);
        var acting = await AdminTestKit.SignedInAsync(fixture, actingName, client: fixture.Client(factory));
        Assert.Contains("Tắt xác thực 2 bước của người này", await acting.PageAsync($"/admin/users?user={target.Id}"));
        var manager = await AdminTestKit.SignedInAsync(fixture, await AdminTestKit.CreateUserAsync(fixture, AdminRoles.Manager), client: fixture.Client(factory));
        await manager.PageAsync("/admin/account");
        Assert.StartsWith("/admin/denied", AdminTestKit.Where(await manager.PostAsync($"/admin/users/{target.Id}/2fa-off", new())));
        Assert.NotNull((await fixture.WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == target.Id))).TotpEnabledAt);

        await acting.PageAsync($"/admin/users?user={target.Id}");
        var off = await acting.PostAsync($"/admin/users/{target.Id}/2fa-off", new());

        Assert.Contains("Đã tắt xác thực 2 bước của người này.", await acting.PageAsync(off.Headers.Location!.OriginalString));
        Assert.Null((await fixture.WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == target.Id))).TotpEnabledAt);
        var line = await fixture.WithDbAsync(db => db.AdminAudit.AsNoTracking().SingleAsync(e => e.UserName == actingName));
        Assert.Equal((AuditActions.TotpChange, $"user:{target.Id}"), (line.Action, line.Target));
        await AdminTestKit.SignedInAsync(fixture, target.UserName);   // the password alone signs in again
    }
}
