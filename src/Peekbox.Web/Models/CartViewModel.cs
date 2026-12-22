using Peekbox.Web.Content;
using Peekbox.Web.Services;

namespace Peekbox.Web.Models;

// The cart (F37, F39, F40). Box is null when the cart is empty: no hamper, or a hamper without items. DateOpen is false
// when the saved delivery date can no longer be delivered (today or earlier); the box is still shown, but it cannot go on.
public sealed record CartViewModel(Box? Box, bool DateOpen, string? CouponError = null, string? CouponTyped = null,
    IReadOnlyList<WardOption>? Wards = null, WardOption? Ward = null)
{
    // The fee of the ward the visitor picked in the cart (an estimate before checkout; the order takes the ward chosen there), and what the
    // box comes to with it. Without a ward the total is the goods and packaging as before.
    public long FeeVnd => Ward?.FeeVnd ?? 0;

    public long ToPayVnd => (Box?.PayVnd ?? 0) + FeeVnd;

    // Why "Tiếp tục đặt hàng" is off (the words are in cart.json), or null when the box can go to checkout. The first reason that
    // applies wins; the checkout controller refuses the same boxes (it sends them back here).
    public string? CheckoutReason(CartContent text) =>
        Box is { OutOfDate.Count: > 0 } ? text.ReasonLate
        : Box is { Coupon.Works: false } ? text.ReasonCoupon
        : Box is { DeliveryDate: null } ? text.ReasonNoDate
        : !DateOpen ? text.ReasonDatePast
        : null;

    // Whether the reason is a problem with the box (red) rather than a note.
    public bool Blocked => Box is { OutOfDate.Count: > 0 } || Box is { Coupon.Works: false } || !DateOpen;
}
