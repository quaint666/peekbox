using Microsoft.EntityFrameworkCore;
using Npgsql;
using Peekbox.Web.Data;

namespace Peekbox.Web.Services;

// The boxes of the review form, as typed.
public sealed record ReviewForm(string? Number, string? Phone, string? Rating, string? Name, string? Text);

public enum ReviewSubmit { Created, NotFound, Already, Invalid }

public sealed record ReviewSubmitResult(ReviewSubmit Outcome, IReadOnlyList<string> Problems);

// One approved review as the item page and the home page show it.
public sealed record PublicReview(int Rating, string AuthorName, string Text, DateTimeOffset CreatedAt, string ItemName, string ItemSlug, string ItemImage);

// What the reviews box of an item shows: how many approved reviews, their average and how many of each star (Stars[0] is one star).
public sealed record ReviewStats(int Count, double Average, IReadOnlyList<int> Stars)
{
    public static readonly ReviewStats None = new(0, 0, [0, 0, 0, 0, 0]);
}

// Reviews (F30, wave 4b). Writing one needs a delivered order that holds the item (the order number and the sender's phone, the same two
// facts as the track page); any mismatch gets the one message, so the form does not tell which was wrong. Only approved reviews are read.
public sealed class Reviews(PeekboxDbContext db, TimeProvider clock)
{
    public const int PerPage = 10;

    public async Task<ReviewSubmitResult> SubmitAsync(string slug, ReviewForm form, CancellationToken cancellationToken = default)
    {
        var problems = new List<string>();
        var rating = AdminInput.Number(form.Rating, 1, 5);
        if (rating is null)
        {
            problems.Add("Chọn số sao từ 1 đến 5.");
        }

        var name = AdminInput.Required(form.Name, Review.NameMaxLength, "Tên hiển thị", problems);
        var text = AdminInput.Required(form.Text, Review.TextMaxLength, "Nội dung đánh giá", problems);
        if (problems.Count > 0)
        {
            return new ReviewSubmitResult(ReviewSubmit.Invalid, problems);
        }

        var orderId = OrderNumber.Parse(form.Number);
        var phone = Models.CheckoutCheck.PhoneDigits(form.Phone);
        var product = await db.Products.AsNoTracking().Where(p => p.Slug == slug).Select(p => new { p.Id }).SingleOrDefaultAsync(cancellationToken);
        var match = orderId is not null && product is not null && await db.Orders.AsNoTracking().AnyAsync(o =>
            o.Id == orderId && o.SenderPhone == phone && o.Status == OrderStatus.Delivered && o.Items.Any(i => i.ProductId == product.Id), cancellationToken);
        if (!match)
        {
            return new ReviewSubmitResult(ReviewSubmit.NotFound, []);
        }

        var review = new Review
        {
            ProductId = product!.Id, OrderId = orderId!.Value, Rating = (int)rating!.Value, AuthorName = name, Text = text,
            Status = ReviewStatus.Pending, CreatedAt = clock.GetUtcNow(),
        };
        db.Reviews.Add(review);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.Entry(review).State = EntityState.Detached;
            return new ReviewSubmitResult(ReviewSubmit.Already, []);
        }

        return new ReviewSubmitResult(ReviewSubmit.Created, []);
    }

    public async Task<ReviewStats> StatsAsync(string slug, CancellationToken cancellationToken = default)
    {
        var counts = await db.Reviews.AsNoTracking().Where(r => r.Status == ReviewStatus.Approved && r.Product!.Slug == slug)
            .GroupBy(r => r.Rating).Select(g => new { Rating = g.Key, Count = g.Count() }).ToListAsync(cancellationToken);
        if (counts.Count == 0)
        {
            return ReviewStats.None;
        }

        var stars = Enumerable.Range(1, 5).Select(star => counts.FirstOrDefault(c => c.Rating == star)?.Count ?? 0).ToList();
        var total = stars.Sum();
        return new ReviewStats(total, Math.Round(stars.Select((n, i) => n * (i + 1.0)).Sum() / total, 1), stars);
    }

    public async Task<IReadOnlyList<PublicReview>> ForItemAsync(string slug, CancellationToken cancellationToken = default) =>
        await db.Reviews.AsNoTracking().Where(r => r.Status == ReviewStatus.Approved && r.Product!.Slug == slug)
            .OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id).Take(PerPage)
            .Select(r => new PublicReview(r.Rating, r.AuthorName, r.Text, r.CreatedAt, r.Product!.Name, r.Product.Slug, r.Product.ImagePath)).ToListAsync(cancellationToken);

    // The latest approved reviews of any item, for the home page strip.
    public async Task<IReadOnlyList<PublicReview>> LatestAsync(int take, CancellationToken cancellationToken = default) =>
        await db.Reviews.AsNoTracking().Where(r => r.Status == ReviewStatus.Approved)
            .OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id).Take(take)
            .Select(r => new PublicReview(r.Rating, r.AuthorName, r.Text, r.CreatedAt, r.Product!.Name, r.Product.Slug, r.Product.ImagePath)).ToListAsync(cancellationToken);
}
