using Microsoft.EntityFrameworkCore;
using Peekbox.Web.Data;
using Peekbox.Web.Formatting;

namespace Peekbox.Web.Services;

// Reads the ready hampers and the occasion pages (F15). The money is worked out here from the current prices with
// Pricing, as the visitor's own box is, so a hamper's total always matches what "Chọn hộp này" puts in the box.
public sealed class ReadyHampers(PeekboxDbContext db, OccasionDates dates)
{
    // The occasions in page order, for the links between the pages.
    public Task<List<OccasionLink>> OccasionsAsync(CancellationToken cancellationToken = default) =>
        db.Occasions.AsNoTracking()
            .OrderBy(o => o.SortOrder)
            .Select(o => new OccasionLink(o.Id, o.Name, o.Accent))
            .ToListAsync(cancellationToken);

    // What each home card says about its occasion: how many ready hampers there are and the lowest and highest budget
    // (decision 2026-11-20). An occasion with no hamper has no entry.
    public async Task<Dictionary<string, OccasionSummary>> SummariesAsync(CancellationToken cancellationToken = default)
    {
        var rows = await db.Occasions.AsNoTracking()
            .Where(o => o.Hampers.Any())
            .Select(o => new { o.Id, Count = o.Hampers.Count(), Lowest = o.Hampers.Min(h => h.BudgetVnd), Highest = o.Hampers.Max(h => h.BudgetVnd) })
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(r => r.Id, r => new OccasionSummary(r.Count, r.Lowest, r.Highest));
    }

    // One occasion page: its text and its hampers grouped by budget, lowest first. Null for an unknown occasion.
    public async Task<OccasionPage?> PageAsync(string id, CancellationToken cancellationToken = default)
    {
        var occasion = await db.Occasions.AsNoTracking().FirstOrDefaultAsync(o => o.Id == id, cancellationToken);
        if (occasion is null)
        {
            return null;
        }

        var cards = await CardsAsync(db.ReadyHampers.Where(h => h.Occasions.Any(o => o.Id == id)), cancellationToken);
        var groups = cards.GroupBy(c => c.BudgetVnd).Select(g => new BudgetGroup(g.Key, g.ToList())).ToList();
        return new OccasionPage(occasion, groups, dates.For(id));
    }

    // What the home page draws, in one read: the season's hampers (cheapest first) and the one hamper shown open, which
    // need not be of that season. Featured is null if there is no such hamper.
    public async Task<HomeHampers> ForHomeAsync(string occasionId, string featuredSlug, CancellationToken cancellationToken = default)
    {
        var cards = await CardsAsync(db.ReadyHampers.Where(h => h.Slug == featuredSlug || h.Occasions.Any(o => o.Id == occasionId)), cancellationToken);
        return new HomeHampers(cards.FirstOrDefault(c => c.Slug == featuredSlug), cards.Where(c => c.OccasionIds.Contains(occasionId)).ToList());
    }

    // One hamper by its slug, or null.
    public async Task<ReadyHamperCard?> FindAsync(string slug, CancellationToken cancellationToken = default) =>
        (await CardsAsync(db.ReadyHampers.Where(h => h.Slug == slug), cancellationToken)).SingleOrDefault();

    private static async Task<List<ReadyHamperCard>> CardsAsync(IQueryable<ReadyHamper> hampers, CancellationToken cancellationToken)
    {
        var rows = await hampers.AsNoTracking()
            .Include(h => h.Packaging)
            .Include(h => h.Occasions)
            .Include(h => h.Items).ThenInclude(l => l.Product)
            .OrderBy(h => h.BudgetVnd).ThenBy(h => h.SortOrder)
            .AsSplitQuery()
            .ToListAsync(cancellationToken);

        return rows.Select(Card).ToList();
    }

    private static ReadyHamperCard Card(ReadyHamper h)
    {
        var lines = h.Items.OrderBy(l => l.ProductId).Select(l => new ReadyHamperLine(
            l.Product!.Slug, l.Product.Name, l.Product.Brand, l.Product.WeightGrams, l.Product.Origin, l.Product.ExpiryDate,
            l.Product.PriceVnd, l.Quantity, l.Product.Stock, l.Product.ImagePath)).ToList();
        var items = lines.ToDictionary(l => l.Slug, l => new PricedItem(l.Slug, l.PriceVnd, l.ExpiryDate, l.Stock));
        var packaging = h.Packaging!;
        var quote = Pricing.Quote(h.BudgetVnd, lines.Select(l => new HamperLine(l.Slug, l.Quantity)).ToList(), items, packaging.FeeVnd);
        return new ReadyHamperCard(
            h.Slug, h.Name, h.ForWhom, h.BudgetVnd, h.ImagePath,
            new PackagingOption(packaging.Id, packaging.Name, packaging.Description, packaging.FeeVnd, packaging.ImagePath),
            lines, quote, h.Occasions.OrderBy(o => o.SortOrder).Select(o => o.Id).ToList());
    }
}

public sealed record HomeHampers(ReadyHamperCard? Featured, IReadOnlyList<ReadyHamperCard> Season);

// An occasion as the links between the pages and the builder's chips need it.
public sealed record OccasionLink(string Id, string Name, string Accent);

// The count and the budget range on a home card: "300.000đ – 10 triệu".
public sealed record OccasionSummary(int HamperCount, long LowestVnd, long HighestVnd)
{
    public string BudgetRange => $"{Vnd.Short(LowestVnd)} – {Vnd.Short(HighestVnd)}";
}

// Days: the next date of the occasion, shown under the title (Services/OccasionDates.cs).
public sealed record OccasionPage(Occasion Occasion, IReadOnlyList<BudgetGroup> Groups, IReadOnlyList<OccasionDay> Days)
{
    // Every hamper of the occasion, the cheapest first (what the visitor pays, packaging included). The sort is stable, so
    // two hampers at the same price stay in the order of their budget and their SortOrder.
    public IReadOnlyList<ReadyHamperCard> Hampers => Groups.SelectMany(g => g.Hampers).OrderBy(c => c.Quote.TotalVnd).ToList();
}

public sealed record BudgetGroup(long BudgetVnd, IReadOnlyList<ReadyHamperCard> Hampers);

// One item of a ready hamper, with what the hamper's own page shows for it.
public sealed record ReadyHamperLine(
    string Slug, string Name, string Brand, int WeightGrams, string Origin, DateOnly? ExpiryDate, long PriceVnd, int Quantity, int Stock, string ImagePath)
{
    public long LineVnd => Pricing.LineVnd(PriceVnd, Quantity);
}

// A ready hamper with its money worked out. Quote.TotalVnd is the price on the card: the goods and the packaging.
public sealed record ReadyHamperCard(
    string Slug, string Name, string ForWhom, long BudgetVnd, string ImagePath, PackagingOption Packaging,
    IReadOnlyList<ReadyHamperLine> Lines, Quote Quote, IReadOnlyList<string> OccasionIds)
{
    public int Count => Lines.Sum(l => l.Quantity);

    // The item that expires first, for "HSD sớm nhất"; null when no item has an expiry date.
    public ReadyHamperLine? EarliestExpiry => Lines.Where(l => l.ExpiryDate is not null).MinBy(l => l.ExpiryDate);

    // Items the shop has fewer of than the hamper needs: the card stays listed, its button off, with the reason.
    public IReadOnlyList<ReadyHamperLine> SoldOut => Lines.Where(l => l.Stock < l.Quantity).ToList();

    // The budget after "Chọn hộp này" (decision 2026-12-19, as the builder mockup's app.js line 158): a budget the hamper's total
    // (goods and packaging) fits in is kept as the visitor typed it; a lower one, or none yet (0), goes up to the first budget tier
    // that holds the total. ReadyHamperTests keeps every total at or under the hamper's own tier, so the last fallback is not met.
    public long BudgetAfterUse(long currentVnd) =>
        Quote.TotalVnd <= currentVnd ? currentVnd : BudgetTiers.All.FirstOrDefault(t => t >= Quote.TotalVnd, BudgetVnd);
}
