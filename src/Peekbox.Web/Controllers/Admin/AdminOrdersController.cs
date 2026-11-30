using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Peekbox.Web.Data;
using Peekbox.Web.Models.Admin;
using Peekbox.Web.Navigation;
using Peekbox.Web.Services;
using Peekbox.Web.Services.ZaloPay;

namespace Peekbox.Web.Controllers.Admin;

// The orders of the admin (F57; mockups 02 and state 14). Any staff member may open and move them (they see phones and
// addresses). A move is one step forward at a time, or a cancel (F70). Filters are in the address (GET), so a page can
// be bookmarked and Back keeps the list; the form of one order is a POST that comes back to the same list.
public class AdminOrdersController(AdminOrders orders, AdminItems items, BuilderLimits limits, ZaloPayPayments zaloPay) : AdminControllerBase
{
    private const string NoticeKey = "adminOrdersNotice";
    private const string ErrorKey = "adminOrdersError";

    [HttpGet(SiteLinks.AdminOrdersPath)]
    [HttpHead(SiteLinks.AdminOrdersPath)]
    public async Task<IActionResult> Index(string? date, string? status, string? q, int? order, string? pay, CancellationToken cancellationToken)
    {
        // No "date" at all means today (in Vietnam); "date=" with nothing means every day; a text that is not a date is today.
        DateOnly? day = !Request.Query.ContainsKey("date") ? limits.Today : string.IsNullOrWhiteSpace(date) ? null : ParseDate(date) ?? limits.Today;
        var filter = new AdminOrderFilter(day, OrderLabels.FromKey(status), AdminOrders.Clean(q), AdminOrders.PayKey(pay));
        var list = await orders.ListAsync(filter, cancellationToken);

        var selectedId = order ?? list.Rows.FirstOrDefault()?.Id;
        var selected = selectedId is { } id ? await orders.FindAsync(id, cancellationToken) : null;

        var (newOrders, unpaid, refund) = await orders.AttentionAsync(cancellationToken);
        var (soldOut, low, expired) = await items.CountsAsync(cancellationToken);
        var attention = new AdminAttention(newOrders, unpaid, refund, soldOut, low, expired);

        return View("Index", new AdminOrdersViewModel(filter, list, selected, TempData[NoticeKey] as string, TempData[ErrorKey] as string, limits.Today, zaloPay.IsOn, attention));
    }

    [HttpPost("/admin/orders/{id:int}/save")]
    public async Task<IActionResult> Save(
        int id, string? from, string? to, string? trackingCode, string? adminNote, string? filterDate, string? filterStatus, string? filterQ,
        CancellationToken cancellationToken)
    {
        var day = string.IsNullOrWhiteSpace(filterDate) ? (DateOnly?)null : ParseDate(filterDate);
        string Back() => SiteLinks.AdminOrders(day, OrderLabels.FromKey(filterStatus) is { } s ? OrderLabels.Key(s) : null, AdminOrders.Clean(filterQ), id);

        var fromStatus = OrderLabels.FromKey(from);
        var toStatus = string.IsNullOrEmpty(to) ? fromStatus : OrderLabels.FromKey(to);
        if (fromStatus is null || toStatus is null)
        {
            TempData[ErrorKey] = "Chỉ chuyển được sang bước kế tiếp.";
            return LocalRedirect(Back());
        }

        var number = OrderNumber.Format(id);
        var result = await orders.SaveAsync(id, fromStatus.Value, toStatus.Value, trackingCode, adminNote, cancellationToken);
        switch (result)
        {
            case StatusChange.Saved:
                await AuditAsync(
                    toStatus == fromStatus ? AuditActions.OrderEdit : toStatus == OrderStatus.Cancelled ? AuditActions.OrderCancel : AuditActions.OrderStatus,
                    number,
                    toStatus == fromStatus ? "mã vận đơn hoặc ghi chú" : $"{OrderLabels.Status(fromStatus.Value)} → {OrderLabels.Status(toStatus.Value)}");
                TempData[NoticeKey] = toStatus == fromStatus
                    ? $"Đã lưu đơn {number}."
                    : toStatus == OrderStatus.Cancelled
                        ? $"Đã huỷ đơn {number}, hàng đã trả về kho."
                        : $"Đã lưu đơn {number}, trạng thái: {OrderLabels.Status(toStatus.Value)}.";
                break;
            case StatusChange.NotFound:
                TempData[ErrorKey] = $"Không tìm thấy đơn {number}.";
                return LocalRedirect(SiteLinks.AdminOrders(day, null, null, null));
            case StatusChange.Stale:
                TempData[ErrorKey] = $"Đơn {number} vừa được đổi trạng thái ở nơi khác, nên chưa lưu gì. Trang đã tải lại: kiểm tra rồi lưu lại.";
                break;
            case StatusChange.PaymentMissing:
                TempData[ErrorKey] = $"Đơn {number} thanh toán ZaloPay chưa thành công nên chưa thể chuyển sang Đang giao.";
                break;
            case StatusChange.TooLong:
                TempData[ErrorKey] = $"Mã vận đơn tối đa {OrderAdminRules.TrackingCodeMaxLength} ký tự, ghi chú tối đa {OrderAdminRules.AdminNoteMaxLength} ký tự.";
                break;
            default:
                TempData[ErrorKey] = "Chỉ chuyển được sang bước kế tiếp.";
                break;
        }

        return LocalRedirect(Back());
    }

    // Wave 2: ask ZaloPay again about an order that is not paid (a callback that never came, a payment after a cancel).
    [HttpPost("/admin/orders/{id:int}/reverify")]
    public async Task<IActionResult> Reverify(int id, string? filterDate, string? filterStatus, string? filterQ, CancellationToken cancellationToken)
    {
        var number = OrderNumber.Format(id);
        var result = await orders.ReverifyAsync(id, cancellationToken);
        if (result != PayCheck.Unavailable)
        {
            await AuditAsync(AuditActions.OrderReverify, number, result == PayCheck.Paid ? "ZaloPay xác nhận đã thanh toán" : "ZaloPay chưa báo đã thanh toán");
        }

        if (result == PayCheck.Unavailable)
        {
            TempData[ErrorKey] = "Chưa kết nối được ZaloPay để kiểm tra. Thử lại sau ít phút.";
        }
        else
        {
            TempData[NoticeKey] = result switch
            {
                PayCheck.Paid => $"ZaloPay xác nhận đơn {number} đã được thanh toán.",
                PayCheck.NotYet => $"ZaloPay chưa báo đơn {number} đã được thanh toán.",
                _ => $"Đơn {number} chưa có lần thanh toán ZaloPay nào để kiểm tra.",
            };
        }

        return LocalRedirect(BackTo(id, filterDate, filterStatus, filterQ));
    }

    // Wave 2: the money of a cancelled, paid order was returned in ZaloPay's portal; this only records it.
    [HttpPost("/admin/orders/{id:int}/refunded")]
    public async Task<IActionResult> Refunded(int id, string? filterDate, string? filterStatus, string? filterQ, CancellationToken cancellationToken)
    {
        var number = OrderNumber.Format(id);
        if (await orders.MarkRefundedAsync(id, cancellationToken))
        {
            await AuditAsync(AuditActions.OrderRefunded, number, "ghi nhận đã hoàn tiền");
            TempData[NoticeKey] = $"Đã ghi nhận hoàn tiền cho đơn {number}.";
        }
        else
        {
            TempData[ErrorKey] = $"Đơn {number} không ở trạng thái đã huỷ và đã thanh toán, nên chưa ghi nhận hoàn tiền.";
        }

        return LocalRedirect(BackTo(id, filterDate, filterStatus, filterQ));
    }

    private static string BackTo(int id, string? filterDate, string? filterStatus, string? filterQ) =>
        SiteLinks.AdminOrders(
            string.IsNullOrWhiteSpace(filterDate) ? null : ParseDate(filterDate), OrderLabels.FromKey(filterStatus) is { } s ? OrderLabels.Key(s) : null,
            AdminOrders.Clean(filterQ), id);

    private static DateOnly? ParseDate(string? text) =>
        DateOnly.TryParseExact(text?.Trim(), BuilderLimits.DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;
}
