using System.Globalization;

namespace Peekbox.Web.Services;

// The three filters of step 2 beside the category, search and sort: "Khoảng giá", "Thương hiệu" and "Xuất xứ"
// (decision 2026-12-20, from the mockup's step 2). Inside one filter the ticked values add up (this brand or that one);
// the filters narrow each other (this brand and this origin).
public enum FacetKind { Price, Brand, Origin }

// One price range. The item's price is at least FromVnd and below BelowVnd.
public sealed record PriceRange(string Id, long FromVnd, long BelowVnd);

// One value of a filter as the page lists it: how many items ticking it would show, and whether it is ticked.
public sealed record FacetValue(string Value, int Count, bool Picked);

public sealed record FacetGroup(FacetKind Kind, IReadOnlyList<FacetValue> Values)
{
    public int PickedCount => Values.Count(v => v.Picked);
}

// The values the visitor ticked, cleaned: only values that exist, each once, in the order the page lists them.
public sealed record FacetPicks(IReadOnlyList<string> Prices, IReadOnlyList<string> Brands, IReadOnlyList<string> Origins)
{
    public static FacetPicks None { get; } = new([], [], []);

    public bool Any => Prices.Count + Brands.Count + Origins.Count > 0;

    public IReadOnlyList<string> Of(FacetKind kind) => kind switch
    {
        FacetKind.Price => Prices,
        FacetKind.Brand => Brands,
        _ => Origins,
    };
}

public static class ItemFacets
{
    // The mockup's four ranges (peekbox-builder-final.html, the filters' R list). The labels are in builder.json.
    public static IReadOnlyList<PriceRange> PriceRanges { get; } =
    [
        new("under-100k", 0, 100_000),
        new("100k-200k", 100_000, 200_000),
        new("200k-500k", 200_000, 500_000),
        new("500k-up", 500_000, long.MaxValue),
    ];

    public static IReadOnlyList<FacetKind> Kinds { get; } = Enum.GetValues<FacetKind>();

    // Brands and origins are listed in Vietnamese alphabetical order (Đ after D), as the mockup does.
    private static readonly StringComparer Vietnamese = StringComparer.Create(CultureInfo.GetCultureInfo("vi-VN"), ignoreCase: false);

    public static string PriceRangeOf(long priceVnd) => PriceRanges.First(r => priceVnd >= r.FromVnd && priceVnd < r.BelowVnd).Id;

    public static IReadOnlyList<string> SortedNames(IEnumerable<string> names) => names.Distinct().Order(Vietnamese).ToList();

    // What an address asked for, kept only where it names a real value: an old link or a typo is ignored, never an error.
    public static FacetPicks Clean(IEnumerable<string?>? prices, IEnumerable<string?>? brands, IEnumerable<string?>? origins,
        IReadOnlyList<string> allBrands, IReadOnlyList<string> allOrigins)
    {
        static IReadOnlyList<string> Keep(IEnumerable<string?>? asked, IEnumerable<string> known)
        {
            var wanted = (asked ?? []).Where(a => !string.IsNullOrEmpty(a)).ToHashSet();
            return known.Where(wanted.Contains).ToList();
        }

        return new FacetPicks(Keep(prices, PriceRanges.Select(r => r.Id)), Keep(brands, allBrands), Keep(origins, allOrigins));
    }

    public static string ValueOf(ItemCard item, FacetKind kind) => kind switch
    {
        FacetKind.Price => PriceRangeOf(item.PriceVnd),
        FacetKind.Brand => item.Brand,
        _ => item.Origin,
    };

    // Whether an item passes the ticked values of every filter but `skip` (none skipped when null). A filter with
    // nothing ticked lets every item through.
    public static bool Passes(ItemCard item, FacetPicks picks, FacetKind? skip = null) =>
        Kinds.All(kind => kind == skip || picks.Of(kind).Count == 0 || picks.Of(kind).Contains(ValueOf(item, kind)));

    // The three filters as the page lists them, for the items that the category, the search, "Còn hạn khi giao" and
    // "Vừa ngân sách" already let through. Each filter counts with every other filter applied but its own, so a count
    // says how many items ticking that value would show (the mockup's rule). A value with no item is left out, unless it
    // is ticked: it stays, so it can be unticked.
    public static IReadOnlyList<FacetGroup> Groups(IReadOnlyList<ItemCard> items, FacetPicks picks, IReadOnlyList<string> allBrands, IReadOnlyList<string> allOrigins)
    {
        return Kinds.Select(kind =>
        {
            var counts = items.Where(i => Passes(i, picks, kind)).GroupBy(i => ValueOf(i, kind)).ToDictionary(g => g.Key, g => g.Count());
            IReadOnlyList<string> all = kind switch
            {
                FacetKind.Price => PriceRanges.Select(r => r.Id).ToList(),
                FacetKind.Brand => allBrands,
                _ => allOrigins,
            };
            var values = all
                .Select(v => new FacetValue(v, counts.GetValueOrDefault(v), picks.Of(kind).Contains(v)))
                .Where(v => v.Count > 0 || v.Picked)
                .ToList();
            return new FacetGroup(kind, values);
        }).ToList();
    }
}
