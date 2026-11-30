using Microsoft.EntityFrameworkCore;
using Peekbox.Web.Data;

namespace Peekbox.Web.Services;

// The anonymous counters and the cart flag behind the stats (wave 4c). Nothing here identifies a visitor: a counter is a number per day and
// name, the cart flag is a time on the hamper row. A failure never breaks the page that asked: it is logged and the page goes on.
public sealed class StatsCounters(PeekboxDbContext db, BuilderLimits limits, TimeProvider clock, ILogger<StatsCounters> logger)
{
    public const string ExpiryBlockPrefix = "expiry_block:";

    // Adds one to the counter of today (Vietnam date). One statement, so two requests at the same moment both count.
    public async Task AddAsync(string name, CancellationToken cancellationToken = default)
    {
        try
        {
            var day = limits.Today;
            var cut = name.Length > DailyCounter.NameMaxLength ? name[..DailyCounter.NameMaxLength] : name;
            await db.Database.ExecuteSqlAsync(
                $"""INSERT INTO "DailyCounters" ("Day", "Name", "Count") VALUES ({day}, {cut}, 1) ON CONFLICT ("Day", "Name") DO UPDATE SET "Count" = "DailyCounters"."Count" + 1""",
                cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "A stats counter could not be written");
        }
    }

    // The cart page showed items: the hamper is marked once as having reached the cart. The first view wins; later ones change nothing.
    public async Task CartViewedAsync(int hamperId, CancellationToken cancellationToken = default)
    {
        try
        {
            var now = clock.GetUtcNow();
            await db.Hampers.Where(h => h.Id == hamperId && h.CartViewedAt == null).ExecuteUpdateAsync(s => s.SetProperty(h => h.CartViewedAt, now), cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "The cart flag could not be written");
        }
    }
}
