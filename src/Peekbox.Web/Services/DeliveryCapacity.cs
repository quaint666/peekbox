using Microsoft.EntityFrameworkCore;
using Peekbox.Web.Data;

namespace Peekbox.Web.Services;

// What is left of one day, for the checkout (F42): which of its three windows are full, and, when all three are, the
// nearest day that still has room (null when none is found within the search range).
public sealed record DaySlots(DateOnly Date, IReadOnlySet<DeliveryWindow> Full, DateOnly? NearestFreeDay)
{
    public bool DayFull => Full.Count == DeliveryWindows.All.Count;
}

// One day of the builder's chips: Free is false for a day that is closed, at its own limit or full in every window ("Kín").
public sealed record DayChoice(DateOnly Date, bool Free);

// The setting. The value of the configuration is checked at start so a wrong value stops the site at once; the Owner's Settings
// page (F59) checks it when it is saved, and the saved number is used from then on (SettingsStore).
public sealed record DeliveryLimit(int PerWindow)
{
    public static DeliveryLimit FromConfiguration(IConfiguration configuration) =>
        configuration.GetValue<int?>("Delivery:OrdersPerWindow") is > 0 and var n
            ? new DeliveryLimit(n)
            : throw new InvalidOperationException("Delivery:OrdersPerWindow must be a number above 0 (appsettings.json).");
}

// How many orders one delivery window takes in a day (setting "Delivery:OrdersPerWindow", the owner's number; 30 as
// agreed 2026-11-22). Cancelled orders do not count. Counted from the orders themselves, so there is no second number to
// keep in step. OrderService checks it again inside the transaction that places an order.
public sealed class DeliveryCapacity(PeekboxDbContext db, DeliveryLimit limit, BuilderLimits limits)
{
    // How far from the chosen day the search for a free one looks, each way.
    public const int SearchDays = 30;

    public int PerWindow => limit.PerWindow;

    public IQueryable<Order> Counted => db.Orders.Where(o => o.Status != OrderStatus.Cancelled);

    // The windows of one day that have reached the limit. A closed day, and a day that has taken the most orders its own rule allows
    // (wave 4a), have every window full, so the checkout offers the nearest day that still has room.
    public async Task<DaySlots> SlotsAsync(DateOnly date, CancellationToken cancellationToken = default)
    {
        var from = date.AddDays(-SearchDays);
        var to = date.AddDays(SearchDays);
        var rows = await Counted.AsNoTracking()
            .Where(o => o.DeliveryDate >= from && o.DeliveryDate <= to)
            .GroupBy(o => new { o.DeliveryDate, o.DeliveryWindow })
            .Select(g => new { g.Key.DeliveryDate, g.Key.DeliveryWindow, Count = g.Count() })
            .ToListAsync(cancellationToken);
        var days = await db.DeliveryDays.AsNoTracking().Where(d => d.Date >= from && d.Date <= to).ToDictionaryAsync(d => d.Date, cancellationToken);

        bool Blocked(DateOnly day) => days.TryGetValue(day, out var rule) && DayBlocked(rule, rows.Where(r => r.DeliveryDate == day).Sum(r => r.Count));

        var full = Blocked(date)
            ? DeliveryWindows.All.ToHashSet()
            : FullWindows(rows.Where(r => r.DeliveryDate == date).Select(r => (r.DeliveryWindow, r.Count)));
        if (full.Count < DeliveryWindows.All.Count)
        {
            return new DaySlots(date, full, null);
        }

        // The nearest day with a free window, the later one first when two are as near; only days the builder accepts.
        for (var step = 1; step <= SearchDays; step++)
        {
            foreach (var candidate in new[] { date.AddDays(step), date.AddDays(-step) })
            {
                if (candidate < limits.Earliest || candidate > limits.Latest || Blocked(candidate))
                {
                    continue;
                }

                var taken = rows.Where(r => r.DeliveryDate == candidate).Select(r => (r.DeliveryWindow, r.Count));
                if (FullWindows(taken).Count < DeliveryWindows.All.Count)
                {
                    return new DaySlots(date, full, candidate);
                }
            }
        }

        return new DaySlots(date, full, null);
    }

    // Wave 5: for the builder's day chips, whether each of `count` days from `from` can still take an order: not closed, not at the
    // day's own limit, and at least one window with room. One look at the orders and the rules for the whole range, not one per day.
    public async Task<IReadOnlyList<DayChoice>> DaysAsync(DateOnly from, int count, CancellationToken cancellationToken = default)
    {
        var to = from.AddDays(count - 1);
        var rows = await Counted.AsNoTracking()
            .Where(o => o.DeliveryDate >= from && o.DeliveryDate <= to)
            .GroupBy(o => new { o.DeliveryDate, o.DeliveryWindow })
            .Select(g => new { g.Key.DeliveryDate, g.Key.DeliveryWindow, Count = g.Count() })
            .ToListAsync(cancellationToken);
        var rules = await db.DeliveryDays.AsNoTracking().Where(d => d.Date >= from && d.Date <= to).ToDictionaryAsync(d => d.Date, cancellationToken);

        return Enumerable.Range(0, count).Select(i =>
        {
            var day = from.AddDays(i);
            var taken = rows.Where(r => r.DeliveryDate == day).Select(r => (r.DeliveryWindow, r.Count)).ToList();
            var blocked = rules.TryGetValue(day, out var rule) && DayBlocked(rule, taken.Sum(t => t.Count));
            var free = !blocked && day <= limits.Latest && FullWindows(taken).Count < DeliveryWindows.All.Count;
            return new DayChoice(day, free);
        }).ToList();
    }

    // A day's own rule says no more orders: it is closed, or it has taken as many as it may (orders already placed stay).
    public static bool DayBlocked(DeliveryDay rule, int takenInDay) => rule.Kind switch
    {
        DeliveryDayKind.Closed => true,
        DeliveryDayKind.Limited => takenInDay >= (rule.Limit ?? 0),
        _ => false,
    };

    private HashSet<DeliveryWindow> FullWindows(IEnumerable<(DeliveryWindow Window, int Count)> counts) =>
        counts.Where(c => c.Count >= PerWindow).Select(c => c.Window).ToHashSet();
}
