using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Peekbox.Web.Data;
using Peekbox.Web.Formatting;
using Peekbox.Web.Models.Admin;
using Peekbox.Web.Navigation;
using Peekbox.Web.Security.Admin;
using Peekbox.Web.Services;

namespace Peekbox.Web.Controllers.Admin;

// Sign in and out of the admin (F56). The only admin controller that lets anyone in; AdminGuardTests lists these actions and
// fails for any other admin action that does not ask for a role.
//
// Every wrong try looks the same to the person ("Tên đăng nhập hoặc mật khẩu không đúng"): an unknown name, a wrong password and a
// switched-off account. An unknown or switched-off name still costs one password hash, so the time does not tell them apart.
// A good password signs in; a wrong one counts against the account (5 in a row lock it for 15 minutes) and against the address
// (RateLimits). There is no "remember me": the cookie is a session cookie of an hour, counted from the last request.
[AdminArea]
[AllowAnonymous]
public class AdminSignInController(
    SignInManager<AdminUser> signIn, UserManager<AdminUser> users, IPasswordHasher<AdminUser> hasher, AdminLockout lockout, RateLimits rateLimits,
    IOptions<IdentityOptions> identityOptions, TimeProvider clock, AdminTotp totp, DummyPasswordHash dummyHash) : Controller
{
    private const string NoticeKey = "adminNotice";

    [HttpGet(SiteLinks.AdminLoginPath)]
    [HttpHead(SiteLinks.AdminLoginPath)]
    public IActionResult Login(string? returnUrl)
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            return LocalRedirect(SafeReturn(returnUrl));
        }

        return View(new AdminLoginViewModel("", null, SafeReturn(returnUrl), false, TempData[NoticeKey] as string));
    }

    [HttpPost(SiteLinks.AdminLoginPath)]
    public async Task<IActionResult> Login(string? userName, string? password, string? returnUrl, CancellationToken cancellationToken)
    {
        userName = (userName ?? "").Trim();
        var back = SafeReturn(returnUrl);
        if (userName.Length == 0 || string.IsNullOrEmpty(password))
        {
            return View(new AdminLoginViewModel(userName, "Nhập tên đăng nhập và mật khẩu.", back, false));
        }

        // Longer than any real name or password: a wrong try without any hashing (a megabyte of text would cost real time).
        if (userName.Length > AdminUser.UserNameMaxLength || password.Length > AdminSignInExtensions.PasswordMaxLength)
        {
            return Refused(userName.Length > AdminUser.UserNameMaxLength ? "" : userName, back);
        }

        if (rateLimits.AdminLoginBlocked(HttpContext))
        {
            return TooMany(userName, back);
        }

        // Only a few tries are worked on at once, and the address's limit is asked again after the wait (RateLimits).
        using var slot = await rateLimits.PasswordSlotAsync(cancellationToken);
        if (!slot.IsAcquired || rateLimits.AdminLoginBlocked(HttpContext))
        {
            return TooMany(userName, back);
        }

        var user = await users.FindByNameAsync(userName);
        if (user is null || !user.IsActive)
        {
            hasher.VerifyHashedPassword(user ?? new AdminUser { DisplayName = "-" }, dummyHash.Value, password);
            return Refused(userName, back);
        }

        // Locked already: even the right password is refused, and it does not count as a new wrong one.
        if (AdminLockout.LockedUntil(user, clock.GetUtcNow()) is { } lockedUntil)
        {
            rateLimits.RecordAdminLoginFailure(HttpContext);
            return LockedPage(lockedUntil, userName, back);
        }

        if (!await users.CheckPasswordAsync(user, password))
        {
            // Counted by one UPDATE (AdminLockout), so guesses sent at the same moment are all counted. The try that
            // makes the 5th says so at once, not on the next.
            rateLimits.RecordAdminLoginFailure(HttpContext);
            return await lockout.RecordFailureAsync(user.Id, cancellationToken) is { } nowLockedUntil
                ? LockedPage(nowLockedUntil, userName, back)
                : Refused(userName, back, record: false);
        }

        // Wave 4c: a person who turned the 2-step code on is not signed in by the password alone. The count of wrong tries is NOT cleared
        // here (only a complete sign-in clears it), or a person who knows the password could try codes for ever, one password between each.
        if (user.TotpEnabledAt is not null)
        {
            return totp.Available
                ? View("Code", new AdminCodeViewModel(totp.IssuePending(user, back), null, false))
                : View("Login", new AdminLoginViewModel(userName, "Tài khoản này dùng xác thực 2 bước nhưng máy chủ chưa có khóa cấu hình, nên chưa đăng nhập được. Hãy báo người quản trị máy chủ.", back, false));
        }

        await lockout.ResetAsync(user.Id, cancellationToken);
        await signIn.SignInAsync(user, isPersistent: false);
        return LocalRedirect(back);
    }

    // The second step (wave 4c): the 6-digit code of the app, or a recovery code, with the pending box that the password step gave.
    // A wrong code counts like a wrong password: against the account (5 in a row lock it) and against the address.
    [HttpPost(SiteLinks.AdminLoginCodePath)]
    public async Task<IActionResult> Code(string? pending, string? code, CancellationToken cancellationToken)
    {
        if (rateLimits.AdminLoginBlocked(HttpContext))
        {
            return TooManyCodes(pending);
        }

        // As for passwords: codes sent at the same moment would otherwise all be checked before the lockout counted any.
        using var slot = await rateLimits.PasswordSlotAsync(cancellationToken);
        if (!slot.IsAcquired || rateLimits.AdminLoginBlocked(HttpContext))
        {
            return TooManyCodes(pending);
        }

        if (code is { Length: > 64 } || await totp.ReadPendingAsync(pending, cancellationToken) is not { } found)
        {
            TempData[NoticeKey] = "Phiên nhập mã đã hết hạn hoặc không dùng được. Hãy đăng nhập lại.";
            return LocalRedirect(SiteLinks.AdminLoginPath);
        }

        var (user, back) = found;
        if (AdminLockout.LockedUntil(user, clock.GetUtcNow()) is { } lockedUntil)
        {
            rateLimits.RecordAdminLoginFailure(HttpContext);
            return LockedPage(lockedUntil, user.UserName ?? "", SafeReturn(back));
        }

        if (!await totp.VerifyAsync(user, code, cancellationToken))
        {
            rateLimits.RecordAdminLoginFailure(HttpContext);
            return await lockout.RecordFailureAsync(user.Id, cancellationToken) is { } nowLockedUntil
                ? LockedPage(nowLockedUntil, user.UserName ?? "", SafeReturn(back))
                : View("Code", new AdminCodeViewModel(totp.IssuePending(user, back), "Mã chưa đúng hoặc đã dùng rồi. Nhập mã mới của ứng dụng, hoặc một mã khôi phục.", false));
        }

        await lockout.ResetAsync(user.Id, cancellationToken);
        await signIn.SignInAsync(user, isPersistent: false);
        return LocalRedirect(SafeReturn(back));
    }

    [HttpPost(SiteLinks.AdminLogoutPath)]
    public async Task<IActionResult> Logout()
    {
        await signIn.SignOutAsync();
        TempData[NoticeKey] = "Bạn đã đăng xuất.";
        return LocalRedirect(SiteLinks.AdminLoginPath);
    }

    private const string TooManyText = "Bạn đã thử quá nhiều lần. Hãy đợi vài phút rồi thử lại.";

    private ViewResult TooMany(string userName, string back)
    {
        Response.StatusCode = StatusCodes.Status429TooManyRequests;
        return View("Login", new AdminLoginViewModel(userName, TooManyText, back, false));
    }

    private ViewResult TooManyCodes(string? pending)
    {
        Response.StatusCode = StatusCodes.Status429TooManyRequests;
        return View("Code", new AdminCodeViewModel(pending ?? "", TooManyText, false));
    }

    private ViewResult Refused(string userName, string back, bool record = true)
    {
        if (record)
        {
            rateLimits.RecordAdminLoginFailure(HttpContext);
        }

        return View("Login", new AdminLoginViewModel(userName, "Tên đăng nhập hoặc mật khẩu không đúng.", back, false));
    }

    private ViewResult LockedPage(DateTimeOffset until, string userName, string back)
    {
        var options = identityOptions.Value.Lockout;
        return View("Login", new AdminLoginViewModel(
            userName,
            $"Đã nhập sai {options.MaxFailedAccessAttempts} lần. Vì an toàn, đăng nhập bị khóa {(int)options.DefaultLockoutTimeSpan.TotalMinutes} phút. Thử lại sau {VnDate.Clock(until)}.",
            back,
            Locked: true));
    }

    // Only an address inside the admin: a link made to send someone elsewhere after signing in is ignored.
    private string SafeReturn(string? returnUrl) =>
        !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) && returnUrl.StartsWith(SiteLinks.AdminPath + "/", StringComparison.Ordinal)
            ? returnUrl
            : SiteLinks.AdminOrdersPath;
}
