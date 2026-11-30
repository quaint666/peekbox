using Microsoft.EntityFrameworkCore;
using Peekbox.Web.Data;

namespace Peekbox.Web.Services;

public sealed record AdminReviewRow(int Id, string AuthorName, int Rating, string Text, string ItemName, string ItemSlug, string OrderNumber, DateTimeOffset CreatedAt, ReviewStatus Status);

public sealed record AdminReviewCounts(int Pending, int Approved, int Hidden);

public enum ReviewDecision { Done, NotFound, Same }

// The reviews of the admin (F30, wave 4b; Manager and Owner, mockup 08): Pending, Approved and Hidden as tabs, and an approve or hide
// button on each. A decision is one conditional UPDATE, so two people deciding the same review cannot both change it.
public sealed class AdminReviews(PeekboxDbContext db, TimeProvider clock)
{
    public const int ListLimit = 100;

    public static string StatusKey(ReviewStatus status) => status.ToString().ToLowerInvariant();

    public static ReviewStatus StatusOf(string? key) => key?.Trim().ToLowerInvariant() switch
    {
        "approved" => ReviewStatus.Approved,
        "hidden" => ReviewStatus.Hidden,
        _ => ReviewStatus.Pending,
    };

    public async Task<AdminReviewCounts> CountsAsync(CancellationToken cancellationToken = default)
    {
        var counts = await db.Reviews.AsNoTracking().GroupBy(r => r.Status).Select(g => new { Status = g.Key, Count = g.Count() }).ToListAsync(cancellationToken);
        int Of(ReviewStatus status) => counts.FirstOrDefault(c => c.Status == status)?.Count ?? 0;
        return new AdminReviewCounts(Of(ReviewStatus.Pending), Of(ReviewStatus.Approved), Of(ReviewStatus.Hidden));
    }

    public async Task<IReadOnlyList<AdminReviewRow>> ListAsync(ReviewStatus status, CancellationToken cancellationToken = default)
    {
        var rows = await db.Reviews.AsNoTracking().Where(r => r.Status == status)
            .OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id).Take(ListLimit)
            .Select(r => new { r.Id, r.AuthorName, r.Rating, r.Text, ItemName = r.Product!.Name, ItemSlug = r.Product.Slug, r.OrderId, r.CreatedAt, r.Status })
            .ToListAsync(cancellationToken);
        return rows.Select(r => new AdminReviewRow(r.Id, r.AuthorName, r.Rating, r.Text, r.ItemName, r.ItemSlug, OrderNumber.Format(r.OrderId), r.CreatedAt, r.Status)).ToList();
    }

    // Approve or hide. Same: it already is in that state (someone else just did it), nothing is written.
    public async Task<(ReviewDecision Outcome, string Summary)> DecideAsync(int id, ReviewStatus to, int userId, CancellationToken cancellationToken = default)
    {
        var now = clock.GetUtcNow();
        var rows = await db.Reviews.Where(r => r.Id == id && r.Status != to)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, to).SetProperty(r => r.DecidedAt, now).SetProperty(r => r.DecidedBy, userId), cancellationToken);
        var info = await db.Reviews.AsNoTracking().Where(r => r.Id == id).Select(r => new { r.AuthorName, ItemName = r.Product!.Name }).SingleOrDefaultAsync(cancellationToken);
        if (info is null)
        {
            return (ReviewDecision.NotFound, "");
        }

        return (rows == 1 ? ReviewDecision.Done : ReviewDecision.Same, $"{(to == ReviewStatus.Approved ? "duyệt" : "ẩn")} đánh giá của {info.AuthorName} về {info.ItemName}");
    }
}
