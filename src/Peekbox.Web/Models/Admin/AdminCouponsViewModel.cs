using Peekbox.Web.Data;
using Peekbox.Web.Navigation;
using Peekbox.Web.Services;

namespace Peekbox.Web.Models.Admin;

// The coupons screen. Selected is the open coupon; Creating is the empty form for a new one. Typed is what the form shows when
// the last save was refused (the boxes as typed); null shows the stored values.
public sealed record AdminCouponsViewModel(
    IReadOnlyList<AdminCouponRow> Rows, Coupon? Selected, bool Creating, string? Notice, IReadOnlyList<string> Problems, AdminCouponForm? Typed = null)
{
    public bool FormOpen => Creating || Selected is not null;

    public string Value(Func<AdminCouponForm, string?> typed, string stored) => Typed is { } form ? typed(form) ?? "" : stored;

    public string Link(int id) => SiteLinks.AdminCouponsPath + "?coupon=" + id;
}
