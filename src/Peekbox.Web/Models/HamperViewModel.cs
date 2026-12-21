using Peekbox.Web.Content;
using Peekbox.Web.Data;
using Peekbox.Web.Services;

namespace Peekbox.Web.Models;

// The page of one ready hamper (/hop/{slug}): the hamper, the occasion it is shown under (its colour, kicker and breadcrumb),
// up to three other hampers of the same budget (Others), how many hampers the occasion has (OccasionCount), the visitor's box
// (when it holds items, "Chọn hộp này" asks first) and the words the page shares with the occasion page (Texts).
public sealed record HamperViewModel(
    ReadyHamperCard Card, Occasion Occasion, IReadOnlyList<ReadyHamperCard> Others, int OccasionCount, Box? Box, OccasionsContent Texts)
{
    // The slip shows this many lines; a hamper with more has the rest behind "Xem thêm" (the view and the tests use this one number).
    public const int SlipLinesShown = 4;

    // How many other hampers of the same budget the page offers.
    public const int OthersShown = 3;

    // The "from" of the page's "Chọn hộp này": the occasion's id.
    public string From => Occasion.Id;
}
