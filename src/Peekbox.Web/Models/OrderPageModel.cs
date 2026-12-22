using Peekbox.Web.Data;
using Peekbox.Web.Services;

namespace Peekbox.Web.Models;

// An order's own page (F51; redesigned 2026-12-22 (mockup round 2, "Delivery first")). Everything shown is the copy saved on the
// order, so the page says what was sold even after a price or a name changes. Images come from the products (by id):
// a picture is not part of what was sold.
public sealed record OrderPageModel(Order Order, IReadOnlyDictionary<int, string> Images, string? PayUrl = null, bool ZaloPayOn = false, string? PayNotice = null, bool JustPlaced = false)
{
    // For an hour after it is made the page thanks the buyer and shows the order's code; later it is just "Đơn hàng {number}"
    // (decision 2026-12-22). Not a one-time flag: a buyer coming back from ZaloPay or reloading still gets the thanks.
    public static readonly TimeSpan JustPlacedFor = TimeSpan.FromMinutes(60);

    // Wave 2: a ZaloPay order that waits for its payment, while ZaloPay payments are on. The page then shows the pay button.
    public bool AwaitingZaloPay =>
        ZaloPayOn && Order is { PaymentMethod: PaymentMethod.ZaloPay, PaymentStatus: PaymentStatus.Pending, Status: not OrderStatus.Cancelled };

    // The four steps of the strip, in order. A cancelled order has no strip, only "Đã huỷ".
    public static readonly IReadOnlyList<(OrderStatus Status, string Label)> Steps =
    [
        (OrderStatus.New, OrderLabels.Status(OrderStatus.New)),
        (OrderStatus.Preparing, OrderLabels.Status(OrderStatus.Preparing)),
        (OrderStatus.Delivering, OrderLabels.Status(OrderStatus.Delivering)),
        (OrderStatus.Delivered, OrderLabels.Status(OrderStatus.Delivered)),
    ];

    public bool Cancelled => Order.Status == OrderStatus.Cancelled;

    // F49: a ZaloPay payment that failed on an order that is still on. Cash orders and cancelled orders are never "failed".
    public static bool PaymentFailed(Order order) =>
        order is { PaymentMethod: PaymentMethod.ZaloPay, PaymentStatus: PaymentStatus.Failed, Status: not OrderStatus.Cancelled };

    public bool PayFailed => PaymentFailed(Order);

    // What the customer reads after "Thanh toán:". A paid ZaloPay order says what kind of payment it was: a stand-in ("mô phỏng",
    // decision 2026-11-11) or, in ZaloPay mode, a payment in ZaloPay's sandbox ("thử nghiệm", decision 2026-11-30).
    public string PaymentText => PaymentTextOf(Order, sandbox: ZaloPayOn);

    // The same words for the confirmation email (F61), which has no page model.
    public static string PaymentTextOf(Order order, bool sandbox = false) => (order.PaymentMethod, order.PaymentStatus) switch
    {
        (PaymentMethod.ZaloPay, PaymentStatus.Paid) => sandbox ? "Đã thanh toán qua ZaloPay (thử nghiệm)" : "Đã thanh toán qua ZaloPay (mô phỏng)",
        (PaymentMethod.ZaloPay, PaymentStatus.Failed) => "Thanh toán ZaloPay chưa thành công",
        (PaymentMethod.ZaloPay, PaymentStatus.Refunded) => "Đã hoàn tiền qua ZaloPay",
        (PaymentMethod.ZaloPay, _) => "Chưa thanh toán qua ZaloPay",
        (PaymentMethod.CashOnDelivery, PaymentStatus.Paid) => "Đã thu tiền mặt khi nhận hàng",
        (PaymentMethod.CashOnDelivery, PaymentStatus.Refunded) => "Đã hoàn tiền",
        (PaymentMethod.CashOnDelivery, _) => "Trả tiền mặt khi nhận hàng, chưa thu tiền",
        _ => throw new ArgumentOutOfRangeException(nameof(order), order.PaymentMethod, null),
    };

    // "15/01/2027, sáng 8:00 – 12:00", as drawn.
    public string When => WhenOf(Order);

    public static string WhenOf(Order order)
    {
        var window = DeliveryWindows.Label(order.DeliveryWindow);
        return $"{Formatting.VnDate.Day(order.DeliveryDate)}, {char.ToLowerInvariant(window[0])}{window[1..]}";
    }

    // A saved phone (10 digits) as people read it: "0900 111 111".
    public static string Phone(string digits) => digits.Length == 10 ? $"{digits[..4]} {digits[4..7]} {digits[7..]}" : digits;
}
