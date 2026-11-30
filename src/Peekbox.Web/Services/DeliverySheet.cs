using Microsoft.EntityFrameworkCore;
using Peekbox.Web.Data;

namespace Peekbox.Web.Services;

// One stop of the sheet. CollectVnd is what the courier takes at the door: the whole total of an order paid on delivery that is
// not yet paid, else 0.
public sealed record DeliveryStop(
    int Id, string Number, string RecipientName, string RecipientPhone, string Address, IReadOnlyList<string> Lines, string? CardMessage,
    bool HidePrices, string? AdminNote, string? TrackingCode, OrderStatus Status, long CollectVnd);

public sealed record DeliveryWindowGroup(DeliveryWindow Window, IReadOnlyList<DeliveryStop> Stops);

// The delivery sheet (wave 3): the orders to deliver on one day, by time window, with what the courier and the packer need:
// recipient, phone, address, the items, the card message, whether the prices are hidden, and what to collect. Cancelled orders
// are left out. It is the place where the F43 card message and "hide prices" are finally used by the shop.
public sealed class DeliverySheet(PeekboxDbContext db)
{
    public const int Limit = 500;

    public async Task<IReadOnlyList<DeliveryWindowGroup>> BuildAsync(DateOnly day, CancellationToken cancellationToken = default)
    {
        var orders = await db.Orders.AsNoTracking()
            .Where(o => o.DeliveryDate == day && o.Status != OrderStatus.Cancelled)
            .OrderBy(o => o.DeliveryWindow).ThenBy(o => o.WardName).ThenBy(o => o.Id)
            .Take(Limit)
            .Select(o => new
            {
                o.Id, o.RecipientName, o.RecipientPhone, o.Street, o.WardName, o.DeliveryWindow, o.CardMessage, o.HidePrices, o.AdminNote,
                o.TrackingCode, o.Status, o.PaymentMethod, o.PaymentStatus, o.TotalVnd,
                Lines = o.Items.OrderBy(i => i.Id).Select(i => new { i.Name, i.Quantity }).ToList(),
            })
            .ToListAsync(cancellationToken);

        return DeliveryWindows.All
            .Select(window => new DeliveryWindowGroup(window, orders.Where(o => o.DeliveryWindow == window).Select(o => new DeliveryStop(
                o.Id, OrderNumber.Format(o.Id), o.RecipientName, o.RecipientPhone, $"{o.Street}, {o.WardName}",
                o.Lines.Select(l => l.Quantity > 1 ? $"{l.Name} × {l.Quantity}" : l.Name).ToList(), o.CardMessage, o.HidePrices, o.AdminNote, o.TrackingCode,
                o.Status, o.PaymentMethod == PaymentMethod.CashOnDelivery && o.PaymentStatus != PaymentStatus.Paid ? o.TotalVnd : 0)).ToList()))
            .ToList();
    }
}
