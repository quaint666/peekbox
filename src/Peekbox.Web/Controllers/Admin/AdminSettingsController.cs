using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Peekbox.Web.Models.Admin;
using Peekbox.Web.Navigation;
using Peekbox.Web.Security.Admin;
using Peekbox.Web.Services;

namespace Peekbox.Web.Controllers.Admin;

// The shop's settings (F59): contact details, the season banner, and the orders one delivery window takes. Owner only. They live in
// the database once saved and then win over the environment (Shop__*, Banner__Occasion, Delivery__OrdersPerWindow).
[Authorize(Policy = AdminPolicies.OwnerOnly)]
public class AdminSettingsController(AdminSettings settings) : AdminControllerBase
{
    private const string NoticeKey = "adminSettingsNotice";

    [HttpGet(SiteLinks.AdminSettingsPath)]
    [HttpHead(SiteLinks.AdminSettingsPath)]
    public IActionResult Index() => Page(null, []);

    [HttpPost(SiteLinks.AdminSettingsPath)]
    public async Task<IActionResult> Save(
        string? phone, string? email, string? address, string? supportHours, string? zaloUrl, string? bannerOccasion, string? ordersPerWindow,
        CancellationToken cancellationToken)
    {
        var form = new AdminSettingsForm(phone, email, address, supportHours, zaloUrl, bannerOccasion, ordersPerWindow);
        var result = await settings.SaveAsync(form, cancellationToken);
        if (!result.Saved)
        {
            return Page(form, result.Problems);
        }

        await AuditAsync(AuditActions.SettingsSave, "settings", result.Summary);
        TempData[NoticeKey] = "Đã lưu cài đặt. Trang web đã dùng giá trị mới.";
        return LocalRedirect(SiteLinks.AdminSettingsPath);
    }

    private IActionResult Page(AdminSettingsForm? typed, IReadOnlyList<string> problems) =>
        View("Index", new AdminSettingsViewModel(settings.Current, AdminSettings.Occasions(), TempData[NoticeKey] as string, problems, typed));
}
