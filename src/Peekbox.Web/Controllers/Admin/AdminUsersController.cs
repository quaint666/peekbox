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

// The people who can sign in to the admin (F59). Owner only. Nobody is deleted, only switched off; the last active Owner cannot be
// demoted or switched off. A new person gets a password the Owner types (decision 2026-12-01: no forced change on first sign-in).
[Authorize(Policy = AdminPolicies.OwnerOnly)]
public class AdminUsersController(AdminUsers adminUsers, UserManager<AdminUser> userManager, AdminTotp totp) : AdminControllerBase
{
    private const string NoticeKey = "adminUsersNotice";
    private const string ErrorKey = "adminUsersError";

    [HttpGet(SiteLinks.AdminUsersPath)]
    [HttpHead(SiteLinks.AdminUsersPath)]
    public async Task<IActionResult> Index(int? user, bool? create, CancellationToken cancellationToken) =>
        await ShowAsync(user, create == true, null, [], null, cancellationToken);

    [HttpPost(SiteLinks.AdminUsersPath + "/{id:int}/save")]
    public async Task<IActionResult> Save(int id, string? userName, string? displayName, string? role, string? active, string? password, CancellationToken cancellationToken)
    {
        // id 0 is "new": /admin/users/0/save makes a person.
        var form = new AdminUserForm(userName, displayName, role, active, password);
        var result = await adminUsers.SaveAsync(id, form, cancellationToken);
        switch (result.Outcome)
        {
            case UserSave.Saved:
                if (result.Summary.Length > 0)
                {
                    await AuditAsync(id == 0 ? AuditActions.UserCreate : AuditActions.UserSave, $"user:{result.Id}", result.Summary);
                }

                TempData[NoticeKey] = id == 0 ? "Đã tạo tài khoản." : "Đã lưu tài khoản.";
                return LocalRedirect(SiteLinks.AdminUsersPath + "?user=" + result.Id);
            case UserSave.NotFound:
                TempData[ErrorKey] = "Không tìm thấy tài khoản này.";
                return LocalRedirect(SiteLinks.AdminUsersPath);
            case UserSave.LastOwner:
                TempData[ErrorKey] = "Đây là chủ cửa hàng đang hoạt động cuối cùng, nên chưa đổi vai trò hay tắt được. Hãy tạo hoặc bật một chủ cửa hàng khác trước.";
                return LocalRedirect(SiteLinks.AdminUsersPath + "?user=" + id);
            default:
                return await ShowAsync(id == 0 ? null : id, id == 0, form with { Password = null }, result.Problems, null, cancellationToken);
        }
    }

    [HttpPost(SiteLinks.AdminUsersPath + "/{id:int}/password")]
    public async Task<IActionResult> Password(int id, string? password, CancellationToken cancellationToken)
    {
        var result = await adminUsers.ResetPasswordAsync(id, password, cancellationToken);
        switch (result.Outcome)
        {
            case UserSave.Saved:
                await AuditAsync(AuditActions.UserReset, $"user:{id}", result.Summary);
                TempData[NoticeKey] = "Đã đặt mật khẩu mới. Người này bị đăng xuất khỏi mọi thiết bị.";
                return LocalRedirect(SiteLinks.AdminUsersPath + "?user=" + id);
            case UserSave.NotFound:
                TempData[ErrorKey] = "Không tìm thấy tài khoản này.";
                return LocalRedirect(SiteLinks.AdminUsersPath);
            default:
                return await ShowAsync(id, false, null, [], result.Problems, cancellationToken);
        }
    }

    // Wave 4c: an Owner turns off another person's 2-step code (a lost phone with no recovery code). It does not give anyone a way in: that
    // person still needs the password, and the next sign-in has no second step until they turn it on again.
    [HttpPost(SiteLinks.AdminUsersPath + "/{id:int}/2fa-off")]
    public async Task<IActionResult> TwoStepOff(int id, CancellationToken cancellationToken)
    {
        if (await totp.DisableAsync(id, cancellationToken))
        {
            await AuditAsync(AuditActions.TotpChange, $"user:{id}", "xác thực 2 bước bị tắt bởi chủ cửa hàng");
            TempData[NoticeKey] = "Đã tắt xác thực 2 bước của người này.";
        }
        else
        {
            TempData[ErrorKey] = "Người này không bật xác thực 2 bước.";
        }

        return LocalRedirect(SiteLinks.AdminUsersPath + "?user=" + id);
    }

    private async Task<IActionResult> ShowAsync(int? open, bool creating, AdminUserForm? typed, IReadOnlyList<string> problems, IReadOnlyList<string>? passwordProblems, CancellationToken cancellationToken)
    {
        var rows = await adminUsers.ListAsync(cancellationToken);
        var selected = !creating && open is { } id ? rows.FirstOrDefault(r => r.Id == id) : null;
        int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var me);
        return View("Index", new AdminUsersViewModel(rows, selected, creating, me, TempData[NoticeKey] as string, TempData[ErrorKey] as string, problems, typed, passwordProblems));
    }
}
