using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Peekbox.Web.Data;
using Peekbox.Web.Models.Admin;
using Peekbox.Web.Navigation;
using Peekbox.Web.Security.Admin;
using Peekbox.Web.Services;

namespace Peekbox.Web.Controllers.Admin;

// The Owner's own 2-step code (wave 4c): turn it on with the key typed into an authenticator app and the first code (no QR code: no new
// package, as decided 2026-12-01), see the recovery codes once, turn it off with the password and a code. Owner only; the person's own account only.
[Authorize(Policy = AdminPolicies.OwnerOnly)]
public class AdminTwoStepController(AdminTotp totp, UserManager<AdminUser> users, AdminLockout lockout, TimeProvider clock) : AdminControllerBase
{
    private const string NoticeKey = "adminNotice";
    private const string ErrorKey = "adminTwoStepError";

    [HttpGet(SiteLinks.AdminTwoStepPath)]
    public async Task<IActionResult> Setup()
    {
        var me = await users.GetUserAsync(User);
        if (me is null || !totp.Available || me.TotpEnabledAt is not null)
        {
            TempData[NoticeKey] = !totp.Available ? "Chưa bật được xác thực 2 bước: máy chủ chưa có khóa cấu hình." : "Xác thực 2 bước đã bật rồi.";
            return LocalRedirect(SiteLinks.AdminAccountPath);
        }

        return View("Setup", new AdminSetupViewModel(totp.Begin(me.Id, me.UserName ?? "owner"), null));
    }

    [HttpPost(SiteLinks.AdminTwoStepEnablePath)]
    public async Task<IActionResult> Enable(string? blob, string? code, CancellationToken cancellationToken)
    {
        var me = await users.GetUserAsync(User);
        if (me is null)
        {
            return LocalRedirect(SiteLinks.AdminLoginPath);
        }

        var result = await totp.EnableAsync(me.Id, blob, code, cancellationToken);
        switch (result.Outcome)
        {
            case TotpEnable.Enabled:
                await AuditAsync(AuditActions.TotpChange, $"user:{me.Id}", "bật xác thực 2 bước");
                return View("Codes", new AdminCodesViewModel(result.RecoveryCodes));
            case TotpEnable.BadCode:
                // The same key stays on the page: the person may have mistyped, and a new key would send them back to the app.
                return View("Setup", new AdminSetupViewModel(await Rebuild(me, blob), "Mã chưa đúng. Nhập mã 6 số hiện trong ứng dụng ngay lúc này."));
            case TotpEnable.AlreadyOn:
                TempData[NoticeKey] = "Xác thực 2 bước đã bật rồi.";
                return LocalRedirect(SiteLinks.AdminAccountPath);
            case TotpEnable.Unavailable:
                TempData[NoticeKey] = "Chưa bật được xác thực 2 bước: máy chủ chưa có khóa cấu hình.";
                return LocalRedirect(SiteLinks.AdminAccountPath);
            default:
                TempData[NoticeKey] = "Phiên cài đặt đã hết hạn. Hãy bắt đầu lại.";
                return LocalRedirect(SiteLinks.AdminTwoStepPath);
        }
    }

    // Turning it off needs the password AND a current code (or a recovery code): a stolen session alone cannot remove the second step.
    // A wrong try counts like a wrong password at the sign-in (5 in a row lock the account).
    [HttpPost(SiteLinks.AdminTwoStepDisablePath)]
    public async Task<IActionResult> Disable(string? password, string? code, CancellationToken cancellationToken)
    {
        var me = await users.GetUserAsync(User);
        if (me is null)
        {
            return LocalRedirect(SiteLinks.AdminLoginPath);
        }

        if (AdminLockout.LockedUntil(me, clock.GetUtcNow()) is { } lockedUntil)
        {
            TempData[ErrorKey] = AdminLockout.LockedText(lockedUntil);
            return LocalRedirect(SiteLinks.AdminAccountPath);
        }

        if (string.IsNullOrEmpty(password) || password.Length > AdminSignInExtensions.PasswordMaxLength
            || !await users.CheckPasswordAsync(me, password) || !await totp.VerifyAsync(me, code, cancellationToken))
        {
            if (await lockout.RecordFailureAsync(me.Id, cancellationToken) is not null)
            {
                await lockout.EndSessionsAsync(me.Id, cancellationToken);
                return LocalRedirect(SiteLinks.AdminLoginPath);
            }

            TempData[ErrorKey] = "Mật khẩu hoặc mã chưa đúng, nên chưa tắt được xác thực 2 bước.";
            return LocalRedirect(SiteLinks.AdminAccountPath);
        }

        await lockout.ResetAsync(me.Id, cancellationToken);
        await totp.DisableAsync(me.Id, cancellationToken);
        await AuditAsync(AuditActions.TotpChange, $"user:{me.Id}", "tắt xác thực 2 bước");
        TempData[NoticeKey] = "Đã tắt xác thực 2 bước.";
        return LocalRedirect(SiteLinks.AdminAccountPath);
    }

    // The key and the address of a page that is shown again after a wrong code: read back from the box it came in.
    private Task<TotpSetup> Rebuild(AdminUser me, string? blob) => Task.FromResult(totp.Restore(me.Id, me.UserName ?? "owner", blob) ?? totp.Begin(me.Id, me.UserName ?? "owner"));
}
