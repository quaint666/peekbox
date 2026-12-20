using Peekbox.Web.Content;
using Peekbox.Web.Services;

namespace Peekbox.Web.Models;

// One filter's ticks on step 2 (_FacetList): where it is drawn (IdPrefix keeps the ids of the drop-down and the "Lọc"
// sheet apart) and the words of its values.
public sealed record FacetListView(FacetGroup Group, string IdPrefix, BuilderItemsText Text)
{
    // The address's name of the filter: price, brand, origin (ItemListQuery writes the same).
    public string Field => Group.Kind switch
    {
        FacetKind.Price => "price",
        FacetKind.Brand => "brand",
        _ => "origin",
    };

    public string Title => Group.Kind switch
    {
        FacetKind.Price => Text.Price,
        FacetKind.Brand => Text.Brand,
        _ => Text.Origin,
    };

    // A price range is written with its words from builder.json; a brand or an origin is its own name.
    public string Label(string value)
    {
        if (Group.Kind != FacetKind.Price)
        {
            return value;
        }

        var index = ItemFacets.PriceRanges.Select(r => r.Id).ToList().IndexOf(value);
        return index >= 0 && index < Text.Prices.Count ? Text.Prices[index] : value;
    }
}
