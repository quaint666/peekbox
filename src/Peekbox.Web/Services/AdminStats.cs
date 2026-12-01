using Microsoft.EntityFrameworkCore;
using Peekbox.Web.Data;

namespace Peekbox.Web.Services;

// One period's totals. Orders and revenue count the orders that were not cancelled (an order waiting for its payment counts; Collected is
// the part already paid). Average is revenue per order, 0 with no order.
public sealed record PeriodTotals(int Orders, long RevenueVnd, long CollectedVnd, long AverageVnd, int Cancelled, double CancelRate, long DiscountVnd, int CouponOrders);

public sealed record DayPoint(DateOnly Day, int Orders, long RevenueVnd);

public sealed record PaymentMix(PaymentMethod Method, int Orders, long RevenueVnd);

public sealed record StatusCount(OrderStatus Status, int Orders);

public sealed record WindowCount(DeliveryWindow Window, int Orders);

// The builder funnel, from the hampers made in the period: a budget and a date saved, at least one item, the cart page opened, ordered.
public sealed record FunnelSteps(int Started, int WithItems, int CartViewed, int Ordered);

public sealed record TopItem(string Slug, string Name, int Boxes, long RevenueVnd, long Blocked);

public sealed record CustomerStats(int Customers, int Repeat);

public sealed record StatsReport(
    int Days, DateOnly From, DateOnly To, PeriodTotals Current, PeriodTotals Previous, IReadOnlyList<DayPoint> PerDay, IReadOnlyList<PaymentMix> ByPayment,
    IReadOnlyList<StatusCount> ByStatus, IReadOnlyList<WindowCount> ByWindow, FunnelSteps Funnel, IReadOnlyList<TopItem> TopItems, long BlockedTotal,
    CustomerStats Customers, int RefundsToRecord, int ReviewsPending, double RatingAverage, int RatingCount)
{
    // Percent change of a number against the period before; null when the period before had none (a change from zero says nothing).
    public static double? Change(double now, double before) => before == 0 ? null : (now - before) / before * 100;
}

// The numbers of the stats screen (wave 4c; Manager and Owner, mockup 09). The ranges are 7, 30 or 90 days ending today (Vietnam date), each
// compared with the same number of days before. Orders are read once for both periods and added up here; a shop of this size has
// a few hundred a month. Nothing in it names a visitor: the customer figure only says how many of a period's senders had ordered before.
public sealed class AdminStats(PeekboxDbContext db, BuilderLimits limits)
{
    public static readonly int[] Ranges = [7, 30, 90];

    public const int OrderCap = 50_000;

    public static int RangeOf(string? text) => int.TryParse(text, out var days) && Ranges.Contains(days) ? days : 30;

    public async Task<StatsReport> ReportAsync(int days, CancellationToken cancellationToken = default)
    {
        var to = limits.Today;
        var from = to.AddDays(-(days - 1));
        var prevFrom = from.AddDays(-days);
        var offset = TimeSpan.FromHours(7);
        DateTimeOffset StartOf(DateOnly day) => new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), offset).ToUniversalTime();   // the database takes UTC only
        // Plain values, not the function, inside the queries: a query cannot call a local function.
        var prevStart = StartOf(prevFrom);
        var fromStart = StartOf(from);
        var toEnd = StartOf(to.AddDays(1));

        var rows = await db.Orders.AsNoTracking()
            .Where(o => o.CreatedAt >= prevStart && o.CreatedAt < toEnd)
            .Select(o => new
            {
                o.Id, o.CreatedAt, o.TotalVnd, o.DiscountVnd, o.CouponCode, o.Status, o.PaymentMethod, o.PaymentStatus, o.DeliveryWindow, o.SenderPhone,
            })
            .Take(OrderCap)
            .ToListAsync(cancellationToken);
        var orders = rows.Select(o => (Row: o, Day: DateOnly.FromDateTime(o.CreatedAt.ToOffset(offset).DateTime))).ToList();
        var now = orders.Where(o => o.Day >= from).ToList();
        var before = orders.Where(o => o.Day < from).ToList();

        static PeriodTotals Sum<T>(IReadOnlyCollection<T> source, Func<T, OrderStatus> status, Func<T, long> total, Func<T, PaymentStatus> pay, Func<T, long> discount, Func<T, bool> coupon)
        {
            var kept = source.Where(o => status(o) != OrderStatus.Cancelled).ToList();
            var revenue = kept.Sum(total);
            var cancelled = source.Count - kept.Count;
            return new PeriodTotals(
                kept.Count, revenue, kept.Where(o => pay(o) == PaymentStatus.Paid).Sum(total), kept.Count == 0 ? 0 : revenue / kept.Count, cancelled,
                source.Count == 0 ? 0 : (double)cancelled / source.Count * 100, kept.Sum(discount), kept.Count(coupon));
        }

        var current = Sum(now, o => o.Row.Status, o => o.Row.TotalVnd, o => o.Row.PaymentStatus, o => o.Row.DiscountVnd, o => o.Row.CouponCode is not null);
        var previous = Sum(before, o => o.Row.Status, o => o.Row.TotalVnd, o => o.Row.PaymentStatus, o => o.Row.DiscountVnd, o => o.Row.CouponCode is not null);

        var kept = now.Where(o => o.Row.Status != OrderStatus.Cancelled).ToList();
        var perDay = Enumerable.Range(0, days).Select(n => from.AddDays(n)).Select(day =>
        {
            var ofDay = kept.Where(o => o.Day == day).ToList();
            return new DayPoint(day, ofDay.Count, ofDay.Sum(o => o.Row.TotalVnd));
        }).ToList();
        var byPayment = Enum.GetValues<PaymentMethod>().Select(m => new PaymentMix(m, kept.Count(o => o.Row.PaymentMethod == m), kept.Where(o => o.Row.PaymentMethod == m).Sum(o => (long)o.Row.TotalVnd))).ToList();
        var byStatus = Enum.GetValues<OrderStatus>().Select(s => new StatusCount(s, now.Count(o => o.Row.Status == s))).ToList();
        var byWindow = DeliveryWindows.All.Select(w => new WindowCount(w, kept.Count(o => o.Row.DeliveryWindow == w))).ToList();

        // Hampers made in the period (the ones still there: an unfinished one is deleted 7 months after its last change, beyond every range).
        var hampers = db.Hampers.AsNoTracking().Where(h => h.CreatedAt >= fromStart && h.CreatedAt < toEnd);
        var funnel = new FunnelSteps(
            await hampers.CountAsync(cancellationToken),
            await hampers.CountAsync(h => h.Items.Any(), cancellationToken),
            await hampers.CountAsync(h => h.CartViewedAt != null, cancellationToken),
            await hampers.CountAsync(h => h.OrderId != null, cancellationToken));

        var lines = await db.OrderItems.AsNoTracking()
            .Where(i => i.Order!.CreatedAt >= fromStart && i.Order.CreatedAt < toEnd && i.Order.Status != OrderStatus.Cancelled)
            .Select(i => new { i.ProductId, i.Name, i.Quantity, i.UnitPriceVnd })
            .ToListAsync(cancellationToken);
        var slugs = await db.Products.AsNoTracking().Select(p => new { p.Id, p.Slug }).ToDictionaryAsync(p => p.Id, p => p.Slug, cancellationToken);
        var blocked = await db.DailyCounters.AsNoTracking()
            .Where(c => c.Day >= from && c.Day <= to && c.Name.StartsWith(StatsCounters.ExpiryBlockPrefix))
            .GroupBy(c => c.Name).Select(g => new { g.Key, Count = g.Sum(c => c.Count) }).ToListAsync(cancellationToken);
        var blockedBySlug = blocked.ToDictionary(b => b.Key[StatsCounters.ExpiryBlockPrefix.Length..], b => b.Count);
        var top = lines.GroupBy(l => l.ProductId).Select(g => new TopItem(
                slugs.GetValueOrDefault(g.Key, ""), g.First().Name, g.Sum(l => l.Quantity), g.Sum(l => Pricing.LineVnd(l.UnitPriceVnd, l.Quantity)), blockedBySlug.GetValueOrDefault(slugs.GetValueOrDefault(g.Key, ""))))
            .OrderByDescending(t => t.Boxes).ThenByDescending(t => t.RevenueVnd).Take(10).ToList();

        // Customers: the distinct sender phones of the period's orders, and how many of them had two or more orders (not cancelled) all told.
        var phones = kept.Select(o => (string)o.Row.SenderPhone).Distinct().ToList();
        var repeat = phones.Count == 0 ? 0 : await db.Orders.AsNoTracking().Where(o => o.Status != OrderStatus.Cancelled && phones.Contains(o.SenderPhone))
            .GroupBy(o => o.SenderPhone).CountAsync(g => g.Count() >= 2, cancellationToken);

        var refunds = await db.Orders.CountAsync(o => o.PaymentMethod == PaymentMethod.ZaloPay && o.Status == OrderStatus.Cancelled && o.PaymentStatus == PaymentStatus.Paid, cancellationToken);
        var pending = await db.Reviews.CountAsync(r => r.Status == ReviewStatus.Pending, cancellationToken);
        var ratings = await db.Reviews.AsNoTracking().Where(r => r.Status == ReviewStatus.Approved).GroupBy(r => 1).Select(g => new { Count = g.Count(), Sum = g.Sum(r => r.Rating) }).FirstOrDefaultAsync(cancellationToken);

        return new StatsReport(
            days, from, to, current, previous, perDay, byPayment, byStatus, byWindow, funnel, top, blockedBySlug.Values.Sum(), new CustomerStats(phones.Count, repeat),
            refunds, pending, ratings is null ? 0 : Math.Round((double)ratings.Sum / ratings.Count, 1), ratings?.Count ?? 0);
    }
}
