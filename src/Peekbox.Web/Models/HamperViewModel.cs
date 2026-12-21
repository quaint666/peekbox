using Peekbox.Web.Data;
using Peekbox.Web.Services;

namespace Peekbox.Web.Models;

// The page of one ready hamper (/hop/{slug}): the hamper, the occasion it is shown under (its colour and breadcrumb), the
// other hampers of that occasion and the visitor's box (when it holds items, "Chọn hộp này" asks first).
public sealed record HamperViewModel(ReadyHamperCard Card, Occasion Occasion, IReadOnlyList<ReadyHamperCard> Related, Box? Box)
{
    // The "from" of the page's "Chọn hộp này": the occasion's id.
    public string From => Occasion.Id;
}
