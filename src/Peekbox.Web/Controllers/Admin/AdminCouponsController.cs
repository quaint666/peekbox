using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Peekbox.Web.Models.Admin;
using Peekbox.Web.Navigation;
using Peekbox.Web.Security.Admin;
using Peekbox.Web.Services;

namespace Peekbox.Web.Controllers.Admin;

// The discount codes of the admin (F59). Manager and Owner only. A code is made and edited, never deleted; its code and its use
// counter cannot be edited. A code that is no longer wanted gets an end date in the past.
[Authorize(Policy = AdminPolicies.ManagerUp)]
public class AdminCouponsController(AdminCoupons coupons) : AdminControllerBase
{
    private const string NoticeKey = "adminCouponsNotice";

    [HttpGet(SiteLinks.AdminCouponsPath)]
    [HttpHead(SiteLinks.AdminCouponsPath)]
    public async Task<IActionResult> Index(int? coupon, bool? create, CancellationToken cancellationToken) =>
        await ShowAsync(coupon, create == true, null, [], TempData[NoticeKey] as string, cancellationToken);

    [HttpPost(SiteLinks.AdminCouponsPath + "/{id:int}/save")]
    public async Task<IActionResult> Save(
        int id, string? code, string? kind, string? value, string? minGoods, string? from, string? to, string? maxUses, CancellationToken cancellationToken)
    {
        // id 0 is "new": the route /admin/coupons/0/save makes a coupon.
        var form = new AdminCouponForm(code, kind, value, minGoods, from, to, maxUses);
        var result = await coupons.SaveAsync(id, form, cancellationToken);
        switch (result.Outcome)
        {
            case CouponSave.Saved:
                if (result.Summary.Length > 0)
                {
                    await AuditAsync(id == 0 ? AuditActions.CouponCreate : AuditActions.CouponSave, $"coupon:{result.Id}", result.Summary);
                }

                TempData[NoticeKey] = id == 0 ? "Đã tạo mã giảm giá." : "Đã lưu mã giảm giá.";
                return LocalRedirect(SiteLinks.AdminCouponsPath + "?coupon=" + result.Id);
            case CouponSave.NotFound:
                TempData[NoticeKey] = "Không tìm thấy mã giảm giá này.";
                return LocalRedirect(SiteLinks.AdminCouponsPath);
            default:
                return await ShowAsync(id == 0 ? null : id, id == 0, form, result.Problems, null, cancellationToken);
        }
    }

    private async Task<IActionResult> ShowAsync(int? open, bool creating, AdminCouponForm? typed, IReadOnlyList<string> problems, string? notice, CancellationToken cancellationToken)
    {
        var rows = await coupons.ListAsync(cancellationToken);
        var selected = !creating && open is { } id ? await coupons.FindAsync(id, cancellationToken) : null;
        return View("Index", new AdminCouponsViewModel(rows, selected, creating, notice, problems, typed));
    }
}
