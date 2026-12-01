using System.Text;
using Peekbox.Web.Data;
using Peekbox.Web.Formatting;
using Peekbox.Web.Models;
using Peekbox.Web.Navigation;

namespace Peekbox.Web.Services.Email;

// The emails of an order (F61), written once and with no database, so the tests can read them. They say what was sold from the
// copies saved on the order, show prices even when "hide prices" is on (that flag is for the slip in the box, decision
// 2026-11-11), and carry the link to the order page, which is the way to follow the order (decision 2026-11-14). The link is
// absolute: an email has no site around it.
//
// The buyer's email carries nothing the buyer typed (decision 2026-12-01): no name, address, phone or card message. With a real
// sender, anyone could otherwise have the shop's domain send text of their choosing to any address. It holds only what the
// shop controls (order number, catalogue names, totals, the day and window, the payment state, the link, the shop's contact);
// the typed details are one click away on the order page. The shop's own notice, to the shop's address, has everything.
public static class OrderEmail
{
    public static EmailMessage Build(Order order, string origin, ShopInfo shop)
    {
        var text = new StringBuilder();
        text.AppendLine("Xin chào,");
        text.AppendLine();
        text.AppendLine($"Cảm ơn bạn đã đặt hàng tại Peekbox. Đơn hàng {order.Number} đã được ghi nhận.");
        text.AppendLine();
        Lines(text, order);
        text.AppendLine($"Giao ngày: {OrderPageModel.WhenOf(order)}");
        text.AppendLine($"Thanh toán: {OrderPageModel.PaymentTextOf(order)}");
        text.AppendLine();
        text.AppendLine("Xem địa chỉ giao hàng, lời nhắn trên thiệp và theo dõi đơn hàng của bạn tại:");
        text.AppendLine(Link(order, origin));
        text.AppendLine();
        text.AppendLine($"Cần giúp? Gọi {shop.Phone} hoặc viết tới {shop.Email} (hỗ trợ {shop.SupportHours}).");
        text.AppendLine("Peekbox");

        return new EmailMessage(order.SenderEmail, $"Đơn hàng {order.Number} đã được ghi nhận", text.ToString(), $"order-confirmation/{order.Number}");
    }

    // For the shop, to Email:ShopNotificationTo: the whole order, with what the buyer typed.
    public static EmailMessage BuildShopNotice(Order order, string origin, string to)
    {
        var text = new StringBuilder();
        text.AppendLine($"Có đơn hàng mới {order.Number}.");
        text.AppendLine();
        text.AppendLine($"Người đặt: {order.SenderName}, {OrderPageModel.Phone(order.SenderPhone)}{(order.SenderEmail.Length > 0 ? $", {order.SenderEmail}" : ", không nhập email")}");
        text.AppendLine();
        Lines(text, order);
        text.AppendLine($"Giao ngày: {OrderPageModel.WhenOf(order)}");
        text.AppendLine($"Người nhận: {order.RecipientName}, {OrderPageModel.Phone(order.RecipientPhone)}");
        text.AppendLine($"Địa chỉ: {order.Street}, {order.WardName}");
        text.AppendLine($"Thanh toán: {OrderPageModel.PaymentTextOf(order)}");
        if (order.CardMessage is { } card)
        {
            text.AppendLine($"Lời nhắn trên thiệp: {card}");
        }

        text.AppendLine();
        text.AppendLine(Link(order, origin));
        return new EmailMessage(to, $"Đơn hàng mới {order.Number}", text.ToString(), $"order-shop/{order.Number}");
    }

    private static string Link(Order order, string origin) => origin.TrimEnd('/') + SiteLinks.Order(order.Token);

    // The items and the money, the same in both emails.
    private static void Lines(StringBuilder text, Order order)
    {
        text.AppendLine("Các món trong hộp:");
        foreach (var item in order.Items)
        {
            text.AppendLine($"- {item.Name}{(item.Quantity > 1 ? $" × {item.Quantity}" : "")}: {Vnd.Format(item.UnitPriceVnd * item.Quantity)}");
        }

        text.AppendLine();
        text.AppendLine($"Tiền hàng: {Vnd.Format(order.GoodsVnd)}");
        text.AppendLine($"Đóng gói ({order.PackagingName}): {Vnd.Format(order.PackagingFeeVnd)}");
        if (order.CouponCode is { } coupon)
        {
            text.AppendLine($"Mã {coupon}: −{Vnd.Format(order.DiscountVnd)}");
        }

        text.AppendLine($"Phí giao hàng: {Vnd.Format(order.DeliveryFeeVnd)}");
        text.AppendLine($"Tổng cộng: {Vnd.Format(order.TotalVnd)}");
        if (order.HidePrices)
        {
            text.AppendLine("Gói quà: giá được ẩn bên trong hộp quà.");
        }

        text.AppendLine();
    }
}

// Sends the emails of an order that was just placed: the buyer's confirmation (only when an email was typed; the field is optional) and
// the shop's notice (only when Email:ShopNotificationTo is set). A failed send never fails the order and never stops the other
// email: it is logged without the address or the text, and the order stays as it is (the buyer still has the order page and the
// track page).
public sealed class OrderMailer(OrderService orders, IEmailSender sender, ShopInfo shop, EmailSettings settings, ILogger<OrderMailer> logger)
{
    public async Task SendConfirmationAsync(string orderToken, string origin, CancellationToken cancellationToken = default)
    {
        Order? order;
        try
        {
            order = await orders.FindAsync(orderToken, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "The order to send emails for could not be read; the order is placed.");
            return;
        }

        if (order is null)
        {
            return;
        }

        if (order.SenderEmail.Length > 0)
        {
            await TrySendAsync(() => OrderEmail.Build(order, origin, shop), "confirmation", cancellationToken);
        }

        if (settings.ShopNotificationTo is { } to)
        {
            await TrySendAsync(() => OrderEmail.BuildShopNotice(order, origin, to), "shop notice", cancellationToken);
        }
    }

    private async Task TrySendAsync(Func<EmailMessage> build, string kind, CancellationToken cancellationToken)
    {
        try
        {
            await sender.SendAsync(build(), cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError("The {Kind} email of an order could not be sent; the order is placed. {Reason}", kind, exception.Message);
        }
    }
}
