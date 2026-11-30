using Microsoft.EntityFrameworkCore;
using Peekbox.Web.Data;

namespace Peekbox.Web.Services.ZaloPay;

// The unpaid hold (decision 2026-11-30; Bloomy has none): a ZaloPay order that is still unpaid 30 minutes after it was placed or after its latest payment attempt is
// cancelled, so the items it holds go back to stock and its delivery window is free again. Before cancelling, ZaloPay is asked
// once about the order: a payment whose callback never arrived is marked paid instead of being cancelled. A payment that comes
// after the cancel is still recorded (paid and cancelled, a refund is owed). Runs once a minute, only in ZaloPay mode; with one
// instance of the site there is nothing to share.
public sealed class UnpaidOrderExpiry(IServiceScopeFactory scopes, PaymentSettings settings, TimeProvider clock, ILogger<UnpaidOrderExpiry> logger) : BackgroundService
{
    public static readonly TimeSpan Every = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!settings.UsesZaloPay)
        {
            return;
        }

        using var timer = new PeriodicTimer(Every, clock);
        do
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "The unpaid-order check failed; it will run again in a minute.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    // One pass. Returns how many orders were cancelled (the tests call this instead of waiting for the timer).
    public async Task<int> RunOnceAsync(CancellationToken cancellationToken)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PeekboxDbContext>();
        var payments = scope.ServiceProvider.GetRequiredService<ZaloPayPayments>();
        var cancelling = scope.ServiceProvider.GetRequiredService<OrderCancelling>();

        var cutoff = clock.GetUtcNow() - settings.UnpaidHold;
        var due = await db.Orders.AsNoTracking()
            .Where(o => o.PaymentMethod == PaymentMethod.ZaloPay && o.Status == OrderStatus.New && o.CreatedAt <= cutoff
                && (o.PaymentStatus == PaymentStatus.Pending || o.PaymentStatus == PaymentStatus.Failed))
            .OrderBy(o => o.Id).Select(o => new { o.Id, o.AppTransId }).Take(100).ToListAsync(cancellationToken);

        var cancelled = 0;
        foreach (var (id, attempt) in due.Select(o => (o.Id, o.AppTransId)))
        {
            // The hold counts from the latest payment attempt, so a customer who asks for a new link at minute 29 still has its time.
            if (AppTransId.TimeOf(attempt) is { } madeAt && madeAt > cutoff)
            {
                continue;
            }

            if (await payments.ConfirmAsync(id, cancellationToken) == PayCheck.Paid)
            {
                continue;   // it was paid after all: kept
            }

            if (await cancelling.CancelAsync(id, OrderStatus.New, null, null, keepTexts: true, cancellationToken) == StatusChange.Saved)
            {
                cancelled++;
                logger.LogInformation("Order {OrderId} was cancelled: not paid within {Minutes} minutes.", id, (int)settings.UnpaidHold.TotalMinutes);
            }
        }

        return cancelled;
    }
}
