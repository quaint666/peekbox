using Peekbox.Web.Services;

namespace Peekbox.Web.Models;

// The slip of one ready hamper (Views/Shared/_HamperSlip.cshtml). The words are passed in, so the slip can be used on any page.
public sealed record HamperSlipModel(UseHamperControl Control, string TotalLabel, string QuantityFormat);

// The lines of a slip, its packaging and its total (Views/Shared/_SlipLines.cshtml), shared by the occasion page's slip and the hamper's
// own page. FreePackaging: the word for a packaging with no fee ("Miễn phí"); null leaves a free packaging out. Shown: how many
// lines show before the "Xem thêm" bar (the rest wait inside it); MoreFormat ("Xem thêm {0} món") and LessLabel ("Thu gọn") are
// the bar's two texts, needed only when there can be a bar.
public sealed record SlipLines(
    ReadyHamperCard Card, string TotalLabel, string QuantityFormat, string? FreePackaging = null, int Shown = int.MaxValue, string? MoreFormat = null, string? LessLabel = null);
