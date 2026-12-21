using Peekbox.Web.Content;
using Peekbox.Web.Services;

namespace Peekbox.Web.Models;

// An occasion page (F15): the occasion, the budgets it has (Tiers) and the one chosen (Tier, 0 = all), the hampers shown
// (Cards, cheapest first), the one whose slip is open (Selected, always one of Cards), the visitor's box (when it holds
// items, "Chọn hộp này" asks first, state 31) and the page's text.
public sealed record OccasionViewModel(
    OccasionPage Page, Box? Box, IReadOnlyList<long> Tiers, long Tier, IReadOnlyList<ReadyHamperCard> Cards, ReadyHamperCard Selected, OccasionsContent Texts)
{
    // The line under the title counts every hamper of the occasion, whatever budget is chosen.
    public string Lead => Texts.Lead(Page.Occasion.Id, Page.Groups.Sum(g => g.Hampers.Count));
}

// One hamper's "Chọn hộp này" control: the card, where the visitor comes back to (an occasion id), the visitor's box (null or empty: no question), which copy of the control this is on the
// page (its ids must differ), and whether it is on the hamper's own page (a refusal then comes back there, not to the card).
public sealed record UseHamperControl(ReadyHamperCard Card, string From, Box? Box, string Place, bool Detail = false);

// The slip of one ready hamper (Views/Shared/_HamperSlip.cshtml). The words are passed in, so the slip can be used on any page.
public sealed record HamperSlipModel(UseHamperControl Control, string TotalLabel, string QuantityFormat);
