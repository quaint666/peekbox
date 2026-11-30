using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Peekbox.Web.Data;
using Peekbox.Web.Models.Admin;
using Peekbox.Web.Navigation;
using Peekbox.Web.Security.Admin;
using Peekbox.Web.Services;

namespace Peekbox.Web.Controllers.Admin;

// The reviews (F30, wave 4b; mockup 08): Manager and Owner. Pending, approved and hidden as tabs; approve or hide each review.
[Authorize(Policy = AdminPolicies.ManagerUp)]
public class AdminReviewsController(AdminReviews reviews) : AdminControllerBase
{
    private const string NoticeKey = "adminReviewsNotice";
    private const string ErrorKey = "adminReviewsError";

    [HttpGet(SiteLinks.AdminReviewsPath)]
    [HttpHead(SiteLinks.AdminReviewsPath)]
    public async Task<IActionResult> Index(string? status, CancellationToken cancellationToken)
    {
        var tab = AdminReviews.StatusOf(status);
        return View(new AdminReviewsViewModel(tab, await reviews.CountsAsync(cancellationToken), await reviews.ListAsync(tab, cancellationToken), TempData[NoticeKey] as string, TempData[ErrorKey] as string));
    }

    [HttpPost(SiteLinks.AdminReviewsPath + "/{id:int}/decide")]
    public async Task<IActionResult> Decide(int id, string? to, string? tab, CancellationToken cancellationToken)
    {
        var target = to?.Trim().ToLowerInvariant() switch { "approved" => ReviewStatus.Approved, "hidden" => ReviewStatus.Hidden, _ => (ReviewStatus?)null };
        var back = SiteLinks.AdminReviewsPath + "?status=" + AdminReviews.StatusKey(AdminReviews.StatusOf(tab));
        if (target is null)
        {
            TempData[ErrorKey] = "Chỉ duyệt hoặc ẩn được đánh giá.";
            return LocalRedirect(back);
        }

        _ = int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId);
        var (outcome, summary) = await reviews.DecideAsync(id, target.Value, userId, cancellationToken);
        switch (outcome)
        {
            case ReviewDecision.Done:
                await AuditAsync(AuditActions.ReviewDecide, $"review:{id}", summary);
                TempData[NoticeKey] = target == ReviewStatus.Approved ? "Đã duyệt đánh giá. Đánh giá hiện trên trang món hàng." : "Đã ẩn đánh giá.";
                break;
            case ReviewDecision.Same:
                TempData[NoticeKey] = "Đánh giá này đã ở trạng thái đó rồi.";
                break;
            default:
                TempData[ErrorKey] = "Không tìm thấy đánh giá này.";
                break;
        }

        return LocalRedirect(back);
    }
}
