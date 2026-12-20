using Microsoft.EntityFrameworkCore;
using Peekbox.Web.Data;

namespace Peekbox.Web.Services;

// A category in the "Danh mục" panel: how many items it has and how many of them are in the box (the "✓ n").
public sealed record CategoryChip(string Id, string Name, int Count, int InBox);

// Quantity is how many are in the hamper; Next says whether one more can go in (Pricing.StatusOf), and OverByVnd is how
// far one more would pass the budget (the "Vượt X" button).
public sealed record ItemCard(
    string Slug, string CategoryId, string Name, string Brand, int WeightGrams, string Origin, DateOnly? ExpiryDate,
    long PriceVnd, string ImagePath, bool InDate, bool SoldOut, int Quantity, ItemStatus Next, long OverByVnd);

// One item as its page shows it (F26). The page checks it against the hamper itself, through the Box.
public sealed record ItemDetail(
    string Slug, string Name, string Brand, string CategoryId, string CategoryName, int WeightGrams, string Origin,
    DateOnly? ExpiryDate, long PriceVnd, int Stock, string Description, string ImagePath)
{
    public bool SoldOut => Stock == 0;

    public PricedItem Priced => new(Slug, PriceVnd, ExpiryDate, Stock);
}

// The suggestion list under the search field (F17): items whose name holds the words typed, and the categories of those.
public sealed record ItemSuggestion(string Name, long PriceVnd);

public sealed record SuggestedCategory(string Id, string Name);

public sealed record SearchSuggestions(IReadOnlyList<ItemSuggestion> Items, IReadOnlyList<SuggestedCategory> Categories)
{
    public static SearchSuggestions None { get; } = new([], []);
}

// The sort menu of F19. The view writes the labels; the address uses the short names in ItemSorts.
public enum ItemSort { Default, PriceAsc, PriceDesc, ExpiryLatest, NameAz }

public static class ItemSorts
{
    private static readonly Dictionary<ItemSort, string> Names = new()
    {
        [ItemSort.Default] = "",
        [ItemSort.PriceAsc] = "price-asc",
        [ItemSort.PriceDesc] = "price-desc",
        [ItemSort.ExpiryLatest] = "expiry",
        [ItemSort.NameAz] = "name",
    };

    public static IReadOnlyList<ItemSort> All { get; } = Enum.GetValues<ItemSort>();

    public static string ToQuery(ItemSort sort) => Names[sort];

    // An unknown name (a typo, an old link) is the default order.
    public static ItemSort FromQuery(string? name) => Names.FirstOrDefault(n => n.Value == (name ?? "")).Key;
}

// What the visitor asked for: the address of /builder, as the filter form sends it.
// FitBudget: "Vừa ngân sách", only the items that cost no more than what is left of the budget. Prices, Brands and Origins
// are the ticked values of the three filters (ItemFacets), as the address sends them; Shown is the address's n (ItemPaging).
public sealed record ItemFilter(string? Category = null, bool OnlyInDate = true, string? Search = null, string? Sort = null, bool FitBudget = false,
    IReadOnlyList<string?>? Prices = null, IReadOnlyList<string?>? Brands = null, IReadOnlyList<string?>? Origins = null, int? Shown = null);

// What the item list of /builder shows. Category and Search are null when not used (an unknown category is dropped).
// HiddenCount is how many matching items the "only items in date" checkbox hides (0 when it is off). Items is every match;
// a grid shows the first ShownCount of them (ItemPaging).
public sealed record ItemList(
    IReadOnlyList<CategoryChip> Categories, string? Category, bool OnlyInDate, string? Search, ItemSort Sort,
    IReadOnlyList<ItemCard> Items, int HiddenCount, bool FitBudget = false)
{
    public FacetPicks Picks { get; init; } = FacetPicks.None;

    public SearchSuggestions Suggestions { get; init; } = SearchSuggestions.None;

    public IReadOnlyList<FacetGroup> Facets { get; init; } = [];

    // The address's n, cleaned (ItemPaging.Limit): how many cards a grid shows at most.
    public int ShownLimit { get; init; } = ItemPaging.PageSize;

    // "Tất cả" with no search, the default order and no price, brand or origin ticked shows one sideways row per category
    // (decision 2026-11-17); anything else is one grid, since a sort or a filter across categories only makes sense as one
    // list (decision 2026-12-20). "Vừa ngân sách" and "Còn hạn khi giao" keep the rows.
    public bool AsRows => Category is null && Search is null && Sort == ItemSort.Default && !Picks.Any;

    // The cards on the page: every match in rows, the first pages in a grid.
    public IReadOnlyList<ItemCard> Visible => AsRows || ShownLimit >= Items.Count ? Items : Items.Take(ShownLimit).ToList();

    // How many "Xem thêm" adds (0: no link).
    public int NextCount => AsRows ? 0 : ItemPaging.Next(Items.Count, Visible.Count);

    public int TotalCount => Categories.Sum(c => c.Count);

    public CategoryChip? Chosen => Categories.FirstOrDefault(c => c.Id == Category);
}

// The items of the builder (F16 to F19, F22, F23), checked against the delivery date.
public sealed class ItemCatalog(PeekboxDbContext db)
{
    public const int SearchMaxLength = 100;
    private const int SuggestMinLength = 2;   // one letter matches almost everything
    private const int SuggestItems = 5;
    private const int SuggestCategories = 3;
    private const int SuggestRead = 50;       // name matches read before the out-of-date ones are left out

    // "Contains" for ILIKE: % and _ typed by the visitor are plain characters, not wildcards.
    private static string Escaped(string words) => words.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");

    // Read apart from the list: names only, every tab, no filter except the delivery date's (when the list applies it).
    private async Task<SearchSuggestions> SuggestAsync(
        string words, DateOnly deliveryDate, bool onlyInDate, IReadOnlyList<CategoryChip> categories, CancellationToken cancellationToken)
    {
        var start = Escaped(words) + "%";
        var anywhere = "%" + start;
        var matches = await db.Products.AsNoTracking()
            .Where(p => EF.Functions.ILike(EF.Functions.Unaccent(p.Name), EF.Functions.Unaccent(anywhere), @"\"))
            .OrderByDescending(p => EF.Functions.ILike(EF.Functions.Unaccent(p.Name), EF.Functions.Unaccent(start), @"\"))
            .ThenBy(p => p.Id)
            .Take(SuggestRead)
            .Select(p => new { p.Name, p.PriceVnd, p.CategoryId, p.ExpiryDate })
            .ToListAsync(cancellationToken);
        var kept = matches.Where(p => !onlyInDate || BuilderLimits.IsInDate(p.ExpiryDate, deliveryDate)).ToList();
        var ids = kept.Select(p => p.CategoryId).ToHashSet();
        return new SearchSuggestions(
            kept.Take(SuggestItems).Select(p => new ItemSuggestion(p.Name, p.PriceVnd)).ToList(),
            categories.Where(c => ids.Contains(c.Id)).Take(SuggestCategories).Select(c => new SuggestedCategory(c.Id, c.Name)).ToList());
    }

    public async Task<ItemList> ListAsync(DateOnly deliveryDate, ItemFilter filter, Box box, CancellationToken cancellationToken = default)
    {
        var boxSlugs = box.Lines.Select(l => l.Slug).ToList();
        var inBox = await db.Products.AsNoTracking()
            .Where(p => boxSlugs.Contains(p.Slug))
            .GroupBy(p => p.CategoryId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Count, cancellationToken);
        var categories = (await db.Categories.AsNoTracking()
            .OrderBy(c => c.SortOrder)
            .Select(c => new { c.Id, c.Name, Count = c.Products.Count })
            .ToListAsync(cancellationToken))
            .Select(c => new CategoryChip(c.Id, c.Name, c.Count, inBox.GetValueOrDefault(c.Id)))
            .ToList();

        // An unknown category in the address (a typo, an old link) shows every item instead of an empty page.
        var category = categories.Any(c => c.Id == filter.Category) ? filter.Category : null;
        var names = await db.Products.AsNoTracking().Select(p => new { p.Brand, p.Origin }).Distinct().ToListAsync(cancellationToken);
        var allBrands = ItemFacets.SortedNames(names.Select(n => n.Brand));
        var allOrigins = ItemFacets.SortedNames(names.Select(n => n.Origin));
        var picks = ItemFacets.Clean(filter.Prices, filter.Brands, filter.Origins, allBrands, allOrigins);
        // Spaces typed twice or a pasted line break would otherwise match nothing ("bánh  quy"). Any other control character
        // counts as a space too: a NUL in the address (?q=%00) would make Postgres refuse the query and the page a 500.
        var spaced = filter.Search is null ? null : string.Concat(filter.Search.Select(c => char.IsControl(c) ? ' ' : c));
        var trimmed = spaced is null ? null : string.Join(' ', spaced.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var search = string.IsNullOrEmpty(trimmed) ? null : trimmed.Length > SearchMaxLength ? trimmed[..SearchMaxLength] : trimmed;
        var sort = ItemSorts.FromQuery(filter.Sort);

        var products = db.Products.AsNoTracking();
        if (category is not null)
        {
            products = products.Where(p => p.CategoryId == category);
        }

        if (search is not null)
        {
            // F17: name, brand or origin contains the words, ignoring accents and case.
            // SQL: unaccent("Name") ILIKE unaccent(@pattern) ESCAPE '\'.
            var pattern = "%" + Escaped(search) + "%";
            products = products.Where(p =>
                EF.Functions.ILike(EF.Functions.Unaccent(p.Name), EF.Functions.Unaccent(pattern), @"\")
                || EF.Functions.ILike(EF.Functions.Unaccent(p.Brand), EF.Functions.Unaccent(pattern), @"\")
                || EF.Functions.ILike(EF.Functions.Unaccent(p.Origin), EF.Functions.Unaccent(pattern), @"\"));
        }

        // Ties keep the catalogue order, so the page never reshuffles between two visits.
        products = sort switch
        {
            ItemSort.PriceAsc => products.OrderBy(p => p.PriceVnd).ThenBy(p => p.Id),
            ItemSort.PriceDesc => products.OrderByDescending(p => p.PriceVnd).ThenBy(p => p.Id),
            // Items with no expiry date (not food) come last: this sort is for comparing dates.
            ItemSort.ExpiryLatest => products.OrderBy(p => p.ExpiryDate == null).ThenByDescending(p => p.ExpiryDate).ThenBy(p => p.Id),
            ItemSort.NameAz => products.OrderBy(p => p.Name).ThenBy(p => p.Id),
            _ => products.OrderBy(p => p.Id),
        };

        var rows = await products.ToListAsync(cancellationToken);

        // The shelf-life rule is checked here in C#, not in SQL, so it is written once (BuilderLimits.IsInDate).
        // Whether one more fits is Pricing's call, through the box (the same rules the add button is checked with).
        var all = rows.Select(p => new ItemCard(
            p.Slug, p.CategoryId, p.Name, p.Brand, p.WeightGrams, p.Origin, p.ExpiryDate, p.PriceVnd, p.ImagePath,
            InDate: BuilderLimits.IsInDate(p.ExpiryDate, deliveryDate),
            SoldOut: p.Stock == 0,
            Quantity: box.QuantityOf(p.Slug),
            Next: box.StatusOf(new PricedItem(p.Slug, p.PriceVnd, p.ExpiryDate, p.Stock)),
            OverByVnd: box.OverByVnd(p.PriceVnd))).ToList();

        var listed = filter.OnlyInDate ? all.Where(i => i.InDate).ToList() : all;
        if (filter.FitBudget)
        {
            // Costing exactly what is left fits, as in Pricing.StatusOf; the packaging is kept aside first (decision 2026-12-20).
            listed = listed.Where(i => i.PriceVnd <= box.LeftForItemsVnd).ToList();
        }

        // The three filters count on what the others let through, then narrow it (ItemFacets).
        var shown = listed.Where(i => ItemFacets.Passes(i, picks)).ToList();
        var hidden = filter.OnlyInDate ? all.Count(i => !i.InDate && ItemFacets.Passes(i, picks)) : 0;
        var suggestions = search is { Length: >= SuggestMinLength }
            ? await SuggestAsync(search, deliveryDate, filter.OnlyInDate, categories, cancellationToken)
            : SearchSuggestions.None;
        return new ItemList(categories, category, filter.OnlyInDate, search, sort, shown, hidden, filter.FitBudget)
        {
            Suggestions = suggestions,
            Picks = picks,
            Facets = ItemFacets.Groups(listed, picks, allBrands, allOrigins),
            ShownLimit = ItemPaging.Limit(shown.Count, filter.Shown),
        };
    }

    // "Hay đi cùng" (F65): other items of the same category, the ones closest in price first. Sold out items and items that
    // are not in date for the delivery date are left out (the page has a box, so both are known); an item already in the box stays,
    // with its amount control. Whether one more fits is the box's call, as on the builder's cards.
    public async Task<IReadOnlyList<ItemCard>> TogetherAsync(ItemDetail item, Box box, int count, CancellationToken cancellationToken = default)
    {
        if (box.DeliveryDate is not { } deliveryDate)
        {
            return [];
        }

        var rows = await db.Products.AsNoTracking()
            .Where(p => p.CategoryId == item.CategoryId && p.Slug != item.Slug && p.Stock > 0)
            .ToListAsync(cancellationToken);
        return rows
            .Where(p => BuilderLimits.IsInDate(p.ExpiryDate, deliveryDate))
            .OrderBy(p => Math.Abs(p.PriceVnd - item.PriceVnd)).ThenBy(p => p.Id)
            .Take(count)
            .Select(p => new ItemCard(
                p.Slug, p.CategoryId, p.Name, p.Brand, p.WeightGrams, p.Origin, p.ExpiryDate, p.PriceVnd, p.ImagePath,
                InDate: true, SoldOut: false,
                Quantity: box.QuantityOf(p.Slug),
                Next: box.StatusOf(new PricedItem(p.Slug, p.PriceVnd, p.ExpiryDate, p.Stock)),
                OverByVnd: box.OverByVnd(p.PriceVnd)))
            .ToList();
    }

    // The item page (F26); null for an unknown slug. Every item has a page, sold out or not.
    public Task<ItemDetail?> FindAsync(string slug, CancellationToken cancellationToken = default) =>
        db.Products.AsNoTracking()
            .Where(p => p.Slug == slug)
            .Select(p => new ItemDetail(
                p.Slug, p.Name, p.Brand, p.CategoryId, p.Category!.Name, p.WeightGrams, p.Origin,
                p.ExpiryDate, p.PriceVnd, p.Stock, p.Description, p.ImagePath))
            .FirstOrDefaultAsync(cancellationToken);
}
