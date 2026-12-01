using Peekbox.Web.Data;
using Peekbox.Web.Navigation;
using Peekbox.Web.Services;

namespace Peekbox.Web.Models.Admin;

public sealed record AdminReviewsViewModel(ReviewStatus Tab, AdminReviewCounts Counts, IReadOnlyList<AdminReviewRow> Rows, string? Notice, string? Error)
{
    public string TabLink(ReviewStatus status) => SiteLinks.AdminReviewsPath + "?status=" + AdminReviews.StatusKey(status);
}
