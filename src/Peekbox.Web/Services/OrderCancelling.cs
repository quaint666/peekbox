using Microsoft.EntityFrameworkCore;
using Peekbox.Web.Data;

namespace Peekbox.Web.Services;

// F70: cancelling an order, for staff (the admin panel) and for the unpaid-order timer (ZaloPay). One transaction: the status goes
// to Đã huỷ (one UPDATE that also checks the status it was read in, so a double click, two tabs or the timer racing staff cancel
// once), then every line goes back to stock and the discount code gets its use back. The payment is not touched: a paid ZaloPay
// order stays "paid" and the admin panel says the money is owed back (refund is bookkeeping, done in ZaloPay's portal). Stock rows
// are updated in product-id order, as when an order is placed, so two cancels and an order cannot deadlock.
public sealed class OrderCancelling(PeekboxDbContext db)
{
    // keepTexts: leave the tracking code and the note as they are (the timer has no form); otherwise they are set from the form.
    public async Task<StatusChange> CancelAsync(int id, OrderStatus from, string? tracking, string? note, bool keepTexts, CancellationToken cancellationToken = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var moved = keepTexts
            ? await db.Orders.Where(o => o.Id == id && o.Status == from)
                .ExecuteUpdateAsync(s => s.SetProperty(o => o.Status, OrderStatus.Cancelled), cancellationToken)
            : await db.Orders.Where(o => o.Id == id && o.Status == from)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(o => o.Status, OrderStatus.Cancelled)
                    .SetProperty(o => o.TrackingCode, tracking)
                    .SetProperty(o => o.AdminNote, note), cancellationToken);
        if (moved == 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            var now = await db.Orders.AsNoTracking().Where(o => o.Id == id).Select(o => new { o.Status }).SingleOrDefaultAsync(cancellationToken);
            return now is null ? StatusChange.NotFound : StatusChange.Stale;
        }

        var lines = await db.OrderItems.AsNoTracking().Where(i => i.OrderId == id)
            .GroupBy(i => i.ProductId).Select(g => new { ProductId = g.Key, Quantity = g.Sum(i => i.Quantity) })
            .OrderBy(g => g.ProductId).ToListAsync(cancellationToken);
        foreach (var line in lines)
        {
            await db.Products.Where(p => p.Id == line.ProductId)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.Stock, p => p.Stock + line.Quantity), cancellationToken);
        }

        var code = await db.Orders.AsNoTracking().Where(o => o.Id == id).Select(o => o.CouponCode).SingleAsync(cancellationToken);
        if (code is not null)
        {
            await db.Coupons.Where(c => c.Code == code && c.Uses > 0)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.Uses, c => c.Uses - 1), cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return StatusChange.Saved;
    }
}
