using Peekbox.Web.Services;

namespace Peekbox.Web.Models;

// The item page (F26 to F28). Box and DeliveryDate are null until the visitor has saved a budget and a delivery date
// that can still be delivered; then the page asks them to do that on /builder instead of offering the add button.
// Together is "Hay đi cùng": up to four other items of the same category that the box can still take (empty without a box).
// Reviews is what the reviews box shows; Typed and Problems carry a refused form back to the page, Notice the thanks after a good one.
public sealed record ReviewsBox(ReviewStats Stats, IReadOnlyList<PublicReview> List, string? Notice, IReadOnlyList<string> Problems, ReviewForm? Typed, bool NotFound);

public sealed record ItemViewModel(ItemDetail Item, Box? Box, ReviewsBox Reviews, IReadOnlyList<ItemCard> Together)
{
    public DateOnly? DeliveryDate => Box?.DeliveryDate;

    // Whether the item is in date for the saved delivery date; null when there is no date to check against.
    public bool? InDate => DeliveryDate is { } date ? BuilderLimits.IsInDate(Item.ExpiryDate, date) : null;
}
