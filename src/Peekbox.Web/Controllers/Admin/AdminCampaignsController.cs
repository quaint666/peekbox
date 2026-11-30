using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Peekbox.Web.Models.Admin;
using Peekbox.Web.Navigation;
using Peekbox.Web.Security.Admin;
using Peekbox.Web.Services;

namespace Peekbox.Web.Controllers.Admin;

// The season campaigns (wave 4a; mockup 04, reduced): Manager and Owner. A campaign has an occasion, dates, a banner line, an accent and
// optionally the last delivery day; the banner shows by itself inside the dates. /admin/campaigns/0/save makes a new one.
[Authorize(Policy = AdminPolicies.ManagerUp)]
public class AdminCampaignsController(AdminCampaigns campaigns, BuilderLimits limits) : AdminControllerBase
{
    private const string NoticeKey = "adminCampaignsNotice";

    [HttpGet(SiteLinks.AdminCampaignsPath)]
    [HttpHead(SiteLinks.AdminCampaignsPath)]
    public async Task<IActionResult> Index(int? campaign, bool? create, CancellationToken cancellationToken) =>
        await ShowAsync(campaign, create == true, null, [], TempData[NoticeKey] as string, cancellationToken);

    [HttpPost(SiteLinks.AdminCampaignsPath + "/{id:int}/save")]
    public async Task<IActionResult> Save(
        int id, string? occasion, string? name, string? banner, string? start, string? end, string? deliverUntil, string? accent, CancellationToken cancellationToken)
    {
        var form = new AdminCampaignForm(occasion, name, banner, start, end, deliverUntil, accent);
        var result = await campaigns.SaveAsync(id, form, cancellationToken);
        switch (result.Outcome)
        {
            case CampaignSave.Saved:
                await AuditAsync(AuditActions.CampaignSave, $"campaign:{result.Id}", result.Summary);
                TempData[NoticeKey] = id == 0 ? "Đã tạo chiến dịch." : "Đã lưu chiến dịch. Trang web đã dùng giá trị mới.";
                return LocalRedirect(SiteLinks.AdminCampaignsPath + "?campaign=" + result.Id);
            case CampaignSave.NotFound:
                TempData[NoticeKey] = "Không tìm thấy chiến dịch này.";
                return LocalRedirect(SiteLinks.AdminCampaignsPath);
            default:
                return await ShowAsync(id == 0 ? null : id, id == 0, form, result.Problems, null, cancellationToken);
        }
    }

    [HttpPost(SiteLinks.AdminCampaignsPath + "/{id:int}/delete")]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        var name = await campaigns.DeleteAsync(id, cancellationToken);
        if (name is not null)
        {
            await AuditAsync(AuditActions.CampaignDelete, $"campaign:{id}", name);
        }

        TempData[NoticeKey] = name is null ? "Không tìm thấy chiến dịch này." : "Đã xóa chiến dịch.";
        return LocalRedirect(SiteLinks.AdminCampaignsPath);
    }

    private async Task<IActionResult> ShowAsync(int? open, bool creating, AdminCampaignForm? typed, IReadOnlyList<string> problems, string? notice, CancellationToken cancellationToken)
    {
        var rows = await campaigns.ListAsync(cancellationToken);
        var selected = !creating && open is { } id ? await campaigns.FindAsync(id, cancellationToken) : null;
        return View("Index", new AdminCampaignsViewModel(rows, selected, creating, limits.Today, notice, problems, typed));
    }
}
