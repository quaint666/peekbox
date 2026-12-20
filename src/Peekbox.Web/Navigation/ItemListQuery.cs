using Microsoft.AspNetCore.WebUtilities;
using Peekbox.Web.Services;

namespace Peekbox.Web.Navigation;

// The address of step 2's list (/builder/chon-mon?category=…&price=…&n=48): the one place it is written, for the page's
// links, the "+ Thêm" forms and the way back after them, so a filter added later cannot be kept by one and dropped by
// another. Defaults stay out of the address: "Còn hạn khi giao" on, "Vừa ngân sách" off, one page.
public sealed record ItemListQuery(
    string? Category = null, string? Search = null, string? Sort = null, bool OnlyInDate = true, bool FitBudget = false,
    IReadOnlyList<string>? Prices = null, IReadOnlyList<string>? Brands = null, IReadOnlyList<string>? Origins = null, int Limit = ItemPaging.PageSize)
{
    // The list as the page shows it now.
    public static ItemListQuery Of(ItemList items) => new(
        items.Category, items.Search, ItemSorts.ToQuery(items.Sort), items.OnlyInDate, items.FitBudget,
        items.Picks.Prices, items.Picks.Brands, items.Picks.Origins, items.AsRows ? ItemPaging.PageSize : items.ShownLimit);

    // The same list as a form sent it back (the way back after "+ Thêm"). Nothing is checked here: the list page cleans
    // every value again when it is opened.
    public static ItemListQuery Sent(string? category, string? q, string? sort, bool inDate, bool fit, string[]? price, string[]? brand, string[]? origin, int? n) =>
        new(category, q, sort, inDate, fit, Kept(price), Kept(brand), Kept(origin), n is > ItemPaging.PageSize ? n.Value : ItemPaging.PageSize);

    private static IReadOnlyList<string> Kept(string[]? values) => (values ?? []).Where(v => !string.IsNullOrEmpty(v)).ToList();

    public IEnumerable<KeyValuePair<string, string?>> Pairs()
    {
        var pairs = new List<KeyValuePair<string, string?>>
        {
            new("category", Category), new("q", Search), new("sort", Sort),
            new("inDate", OnlyInDate ? null : "false"), new("fit", FitBudget ? "true" : null),
        };
        pairs.AddRange((Prices ?? []).Select(v => new KeyValuePair<string, string?>("price", v)));
        pairs.AddRange((Brands ?? []).Select(v => new KeyValuePair<string, string?>("brand", v)));
        pairs.AddRange((Origins ?? []).Select(v => new KeyValuePair<string, string?>("origin", v)));
        pairs.Add(new("n", Limit > ItemPaging.PageSize ? Limit.ToString(System.Globalization.CultureInfo.InvariantCulture) : null));
        return pairs.Where(p => !string.IsNullOrEmpty(p.Value));
    }

    // The list page, at an anchor ("#chon-mon", "#mon-25"), or another path that takes the same fields (the "+ Thêm" post).
    public string Href(string anchor = "", string path = SiteLinks.BuilderItemsPath) => QueryHelpers.AddQueryString(path, Pairs()) + anchor;

    // A change of filter starts again at the first page.
    public ItemListQuery FirstPage() => this with { Limit = ItemPaging.PageSize };

    // The suggestion list's two kinds of link. An item: its full name in every category with no tick, so it is surely in the
    // list. A category: that tab, with the words gone.
    public ItemListQuery ForSuggestedItem(string name) => new(Search: name, Sort: Sort, OnlyInDate: OnlyInDate);

    public ItemListQuery ForCategory(string category) => this with { Category = category, Search = null, Limit = ItemPaging.PageSize };

    public ItemListQuery Toggle(FacetKind kind, string value)
    {
        static IReadOnlyList<string> Flip(IReadOnlyList<string>? list, string value) =>
            (list ?? []).Contains(value) ? (list ?? []).Where(v => v != value).ToList() : [.. list ?? [], value];

        return kind switch
        {
            FacetKind.Price => this with { Prices = Flip(Prices, value), Limit = ItemPaging.PageSize },
            FacetKind.Brand => this with { Brands = Flip(Brands, value), Limit = ItemPaging.PageSize },
            _ => this with { Origins = Flip(Origins, value), Limit = ItemPaging.PageSize },
        };
    }

    public ItemListQuery Cleared(FacetKind kind) => kind switch
    {
        FacetKind.Price => this with { Prices = [], Limit = ItemPaging.PageSize },
        FacetKind.Brand => this with { Brands = [], Limit = ItemPaging.PageSize },
        _ => this with { Origins = [], Limit = ItemPaging.PageSize },
    };
}
