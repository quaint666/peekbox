using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Peekbox.Web.Data;
using Peekbox.Web.Services.ZaloPay;

namespace Peekbox.Web.Services;

// What the orders screen asks for (F57). Date null: every day. Status null: every status. Search: free text.
// Pay narrows to the orders that need money looked at: "unpaid" (ZaloPay, not paid, not cancelled) or "refund" (cancelled and paid).
public sealed record AdminOrderFilter(DateOnly? Date, OrderStatus? Status, string? Search, string? Pay = null);

// What needs a person's eye, for the strip on the orders screen (every day, not only the one shown).
public sealed record AdminAttention(int NewOrders, int Unpaid, int Refund, int SoldOut, int LowStock, int PastDate)
{
    public bool Any => NewOrders + Unpaid + Refund + SoldOut + LowStock + PastDate > 0;
}

// One line of the list.
public sealed record AdminOrderRow(int Id, string Number, string RecipientName, int ItemCount, long TotalVnd, PaymentMethod Method, PaymentStatus Payment, OrderStatus Status);

// The list, and how many orders the chosen day holds in all (every status, before the status filter and the search); null
// when no day is chosen. Capped is true when more orders matched than are shown.
public sealed record AdminOrderList(IReadOnlyList<AdminOrderRow> Rows, int? DayCount, bool Capped);

public enum StatusChange
{
    Saved,           // the status moved (or stayed) and the tracking code and the note were saved
    NotFound,        // no such order
    Stale,           // the order is no longer in the status the form was opened with (another person or tab moved it)
    NotAllowed,      // not the next step and not a cancel: a step skipped, backward, or from a final status
    PaymentMissing,  // a ZaloPay order that is not paid cannot go out for delivery
    TooLong,         // the tracking code or the note is longer than the column
}

// The orders of the admin (F57): the list with its filters, one order, and moving an order one step forward. Every write is one
// conditional UPDATE on the status that was read, so two people (or two tabs) moving the same order cannot both win.
public sealed class AdminOrders(PeekboxDbContext db, OrderCancelling cancelling, ZaloPayPayments payments)
{
    // A day cannot hold more than 90 orders today (OrdersPerWindow 30, three windows); the cap is for when that setting is raised.
    public const int ListLimit = 500;

    public const int SearchMaxLength = 60;

    // The one step forward from a status; null for the final ones (Đã giao, Đã huỷ). Cancelling is a different move (CanCancel).
    public static OrderStatus? Next(OrderStatus status) => status switch
    {
        OrderStatus.New => OrderStatus.Preparing,
        OrderStatus.Preparing => OrderStatus.Delivering,
        OrderStatus.Delivering => OrderStatus.Delivered,
        _ => null,
    };

    // F70 (decision 2026-11-14): an order can be cancelled from Mới, Đang chuẩn bị or Đang giao; Đã giao and Đã huỷ are final.
    public static bool CanCancel(OrderStatus status) => status is OrderStatus.New or OrderStatus.Preparing or OrderStatus.Delivering;

    public static string? PayKey(string? pay)
    {
        var key = pay?.Trim().ToLowerInvariant();
        return key is "unpaid" or "refund" ? key : null;
    }

    // The counts of the strip. Orders over every day; the items are counted by the caller (AdminItems.CountsAsync).
    public async Task<(int NewOrders, int Unpaid, int Refund)> AttentionAsync(CancellationToken cancellationToken = default)
    {
        var newOrders = await db.Orders.CountAsync(o => o.Status == OrderStatus.New, cancellationToken);
        var unpaid = await db.Orders.CountAsync(o => o.PaymentMethod == PaymentMethod.ZaloPay && o.Status != OrderStatus.Cancelled
            && (o.PaymentStatus == PaymentStatus.Pending || o.PaymentStatus == PaymentStatus.Failed), cancellationToken);
        var refund = await db.Orders.CountAsync(o => o.PaymentMethod == PaymentMethod.ZaloPay && o.Status == OrderStatus.Cancelled && o.PaymentStatus == PaymentStatus.Paid, cancellationToken);
        return (newOrders, unpaid, refund);
    }

    public async Task<AdminOrderList> ListAsync(AdminOrderFilter filter, CancellationToken cancellationToken = default)
    {
        var orders = db.Orders.AsNoTracking();
        if (filter.Date is { } day)
        {
            orders = orders.Where(o => o.DeliveryDate == day);
        }

        int? dayCount = filter.Date is null ? null : await orders.CountAsync(cancellationToken);

        if (filter.Status is { } status)
        {
            orders = orders.Where(o => o.Status == status);
        }

        switch (PayKey(filter.Pay))
        {
            case "unpaid":
                orders = orders.Where(o => o.PaymentMethod == PaymentMethod.ZaloPay && o.Status != OrderStatus.Cancelled
                    && (o.PaymentStatus == PaymentStatus.Pending || o.PaymentStatus == PaymentStatus.Failed));
                break;
            case "refund":
                orders = orders.Where(o => o.PaymentMethod == PaymentMethod.ZaloPay && o.Status == OrderStatus.Cancelled && o.PaymentStatus == PaymentStatus.Paid);
                break;
        }

        if (Clean(filter.Search) is { } text)
        {
            orders = ApplySearch(orders, text);
        }

        var rows = await orders
            .OrderByDescending(o => o.Id)
            .Take(ListLimit + 1)
            .Select(o => new { o.Id, o.RecipientName, Items = o.Items.Sum(i => i.Quantity), o.TotalVnd, o.PaymentMethod, o.PaymentStatus, o.Status })
            .ToListAsync(cancellationToken);

        return new AdminOrderList(
            rows.Take(ListLimit).Select(r => new AdminOrderRow(r.Id, OrderNumber.Format(r.Id), r.RecipientName, r.Items, r.TotalVnd, r.PaymentMethod, r.PaymentStatus, r.Status)).ToList(),
            dayCount,
            rows.Count > ListLimit);
    }

    // The search box: an order number ("PEEK000123", or "123"), a phone (spaces and dots ignored, a part of it is enough) or a
    // name of the sender or the recipient (accents and case ignored). % and _ are plain characters.
    private static IQueryable<Order> ApplySearch(IQueryable<Order> orders, string text)
    {
        var upper = text.ToUpperInvariant();
        var numberMatch = Regex.Match(upper, @"^PEEK0*(\d{1,9})$", RegexOptions.CultureInvariant);
        if (numberMatch.Success)
        {
            var id = int.Parse(numberMatch.Groups[1].Value, CultureInfo.InvariantCulture);
            return orders.Where(o => o.Id == id);
        }

        var digits = new string(text.Where(char.IsAsciiDigit).ToArray());
        var onlyDigitsAndSeparators = text.All(c => char.IsAsciiDigit(c) || c is ' ' or '.' or '-' or '+');
        var pattern = "%" + text.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_") + "%";
        var phonePattern = "%" + digits + "%";
        var idFromDigits = digits.Length is > 0 and <= 9 && onlyDigitsAndSeparators ? int.Parse(digits, CultureInfo.InvariantCulture) : -1;

        return orders.Where(o =>
            o.Id == idFromDigits
            || (digits.Length >= 3 && onlyDigitsAndSeparators && (EF.Functions.Like(o.SenderPhone, phonePattern) || EF.Functions.Like(o.RecipientPhone, phonePattern)))
            || EF.Functions.ILike(EF.Functions.Unaccent(o.RecipientName), EF.Functions.Unaccent(pattern), @"\")
            || EF.Functions.ILike(EF.Functions.Unaccent(o.SenderName), EF.Functions.Unaccent(pattern), @"\"));
    }

    public static string? Clean(string? search)
    {
        var text = (search ?? "").Trim();
        return text.Length == 0 ? null : text.Length > SearchMaxLength ? text[..SearchMaxLength] : text;
    }

    // One order with its lines, or null.
    public Task<Order?> FindAsync(int id, CancellationToken cancellationToken = default) =>
        db.Orders.AsNoTracking().Include(o => o.Items.OrderBy(i => i.Id)).SingleOrDefaultAsync(o => o.Id == id, cancellationToken);

    // Saves the form of the detail panel: the status (when it is the next step forward), the tracking code and the note. All or
    // nothing, in one UPDATE that also checks the status the form was opened with. A cash-on-delivery order that is delivered is
    // marked paid in the same UPDATE (the courier took the money); a ZaloPay order that is not paid cannot go out for delivery.
    public async Task<StatusChange> SaveAsync(int id, OrderStatus from, OrderStatus to, string? trackingCode, string? adminNote, CancellationToken cancellationToken = default)
    {
        var tracking = Normalize(trackingCode);
        var note = Normalize(adminNote);
        if ((tracking?.Length ?? 0) > OrderAdminRules.TrackingCodeMaxLength || (note?.Length ?? 0) > OrderAdminRules.AdminNoteMaxLength)
        {
            return StatusChange.TooLong;
        }

        if (to == from)
        {
            // The status stays: only the two texts change, whatever the status is by now.
            var saved = await db.Orders.Where(o => o.Id == id)
                .ExecuteUpdateAsync(s => s.SetProperty(o => o.TrackingCode, tracking).SetProperty(o => o.AdminNote, note), cancellationToken);
            return saved == 1 ? StatusChange.Saved : StatusChange.NotFound;
        }

        if (to == OrderStatus.Cancelled && CanCancel(from))
        {
            return await cancelling.CancelAsync(id, from, tracking, note, keepTexts: false, cancellationToken);
        }

        if (Next(from) != to)
        {
            return StatusChange.NotAllowed;
        }

        var moved = await db.Orders
            .Where(o => o.Id == id && o.Status == from
                && (to != OrderStatus.Delivering || o.PaymentMethod != PaymentMethod.ZaloPay || o.PaymentStatus == PaymentStatus.Paid))
            .ExecuteUpdateAsync(s => s
                .SetProperty(o => o.Status, to)
                .SetProperty(o => o.PaymentStatus, o => to == OrderStatus.Delivered && o.PaymentMethod == PaymentMethod.CashOnDelivery && o.PaymentStatus == PaymentStatus.Pending ? PaymentStatus.Paid : o.PaymentStatus)
                .SetProperty(o => o.TrackingCode, tracking)
                .SetProperty(o => o.AdminNote, note), cancellationToken);
        if (moved == 1)
        {
            return StatusChange.Saved;
        }

        // Nothing matched: why? (Read after the fact; the UPDATE above is what decided.)
        var now = await db.Orders.AsNoTracking().Where(o => o.Id == id).Select(o => new { o.Status }).SingleOrDefaultAsync(cancellationToken);
        return now is null ? StatusChange.NotFound : now.Status != from ? StatusChange.Stale : StatusChange.PaymentMissing;
    }

    // Wave 2 (Bloomy's re-verify): asks ZaloPay about the order, whatever its status (a payment can arrive after a cancel).
    public Task<PayCheck> ReverifyAsync(int id, CancellationToken cancellationToken = default) => payments.ConfirmAsync(id, cancellationToken);

    // Wave 2 (refund is bookkeeping, like Bloomy): after the money was returned in ZaloPay's portal, the cancelled and paid order is
    // marked refunded. One UPDATE, only from paid on a cancelled order, so it cannot be done twice or before the order was cancelled.
    public async Task<bool> MarkRefundedAsync(int id, CancellationToken cancellationToken = default) =>
        await db.Orders.Where(o => o.Id == id && o.Status == OrderStatus.Cancelled && o.PaymentStatus == PaymentStatus.Paid)
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.PaymentStatus, PaymentStatus.Refunded), cancellationToken) == 1;

    private static string? Normalize(string? text)
    {
        var trimmed = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        return trimmed.Length == 0 ? null : trimmed;
    }
}
