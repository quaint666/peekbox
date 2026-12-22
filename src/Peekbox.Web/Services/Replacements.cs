using Microsoft.EntityFrameworkCore;
using Peekbox.Web.Data;

namespace Peekbox.Web.Services;

// One item offered in place of one that sold out.
public sealed record Replacement(string Slug, string Name, int WeightGrams, DateOnly? ExpiryDate, long PriceVnd, string ImagePath);

// The offers for one gone item. CategoryId is the gone item's, for the "Xem tất cả món" link.
public sealed record ReplacementRow(string CategoryId, IReadOnlyList<Replacement> Items);

// "Món cùng nhóm vừa số tiền còn lại" on the sold-out page (F50): items of the gone item's category that could go into the box
// right now, by the same rules as the builder (Pricing.StatusOf: stock, the delivery day, the budget with the packaging) and not
// in it already. The dearest first, so the money left is used; then catalogue order.
public sealed class Replacements(PeekboxDbContext db)
{
    public const int PerItem = 3;
    public const int MaxRows = 2;

    public async Task<IReadOnlyList<ReplacementRow>> ForAsync(Box box, IReadOnlyList<SoldOutLine> gone, CancellationToken cancellationToken = default)
    {
        var rows = new List<ReplacementRow>();
        foreach (var line in gone.Take(MaxRows))
        {
            var category = await db.Products.Where(p => p.Slug == line.Slug).Select(p => p.CategoryId).SingleOrDefaultAsync(cancellationToken);
            if (category is null)
            {
                continue;   // the item was deleted meanwhile
            }

            var candidates = await db.Products.AsNoTracking().Where(p => p.CategoryId == category)
                .OrderByDescending(p => p.PriceVnd).ThenBy(p => p.Id).ToListAsync(cancellationToken);
            var fits = candidates
                .Where(p => box.QuantityOf(p.Slug) == 0 && box.StatusOf(new PricedItem(p.Slug, p.PriceVnd, p.ExpiryDate, p.Stock)) == ItemStatus.Ok)
                .Take(PerItem)
                .Select(p => new Replacement(p.Slug, p.Name, p.WeightGrams, p.ExpiryDate, p.PriceVnd, p.ImagePath))
                .ToList();
            rows.Add(new ReplacementRow(category, fits));
        }

        return rows;
    }
}
