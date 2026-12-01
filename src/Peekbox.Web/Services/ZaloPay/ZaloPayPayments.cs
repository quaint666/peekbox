using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Peekbox.Web.Data;
using Peekbox.Web.Navigation;

namespace Peekbox.Web.Services.ZaloPay;

public enum StartOutcome
{
    Started,        // a payment attempt was made; Url is where the customer pays
    Unavailable,    // ZaloPay could not be reached or refused; the order is kept and marked as a failed payment
    NotEligible,    // not a ZaloPay order, already paid or refunded, cancelled, unknown, or ZaloPay mode is off
}

public sealed record PayStart(StartOutcome Outcome, string? Url = null);

public enum PayCheck
{
    Paid,           // ZaloPay says it was paid (now, or earlier)
    NotYet,         // ZaloPay says it was not paid, or is still working on it
    Unavailable,    // ZaloPay could not be reached
    NotEligible,    // not a ZaloPay order that has had an attempt, or ZaloPay mode is off
}

// What we answer ZaloPay's callback with: 1 stop sending it, -1 it is wrong and sending it again will not help, 0 try again later.
public sealed record CallbackAnswer(int Code, string Message);

// A ZaloPay payment, from our side (decision 2026-11-30; Bloomy's idea, adapted): start an attempt, check one with ZaloPay, mark an
// order paid, answer ZaloPay's callback. The one place "paid" is written is MarkPaidAsync: a single conditional UPDATE that only
// moves an order from pending or failed, so a retried callback, a second click and a late payment on a cancelled order are all safe
// (the money did arrive, so it shows as paid, and the admin sees "paid and cancelled": a refund is owed).
public sealed partial class ZaloPayPayments(
    PeekboxDbContext db, PaymentSettings settings, SiteAddress site, BuilderLimits limits, TimeProvider clock,
    ILogger<ZaloPayPayments> logger, IZaloPayGateway? gateway = null)
{
    public bool IsOn => settings.UsesZaloPay && gateway is not null;

    public TimeSpan Hold => settings.UnpaidHold;

    // A fresh attempt for a ZaloPay order that is not paid: a new id each time (ZaloPay refuses an id it has seen), recorded on the
    // order before ZaloPay is called, so a callback for it can always be matched. Bloomy keeps the failure as "pending"; we mark it
    // failed so the customer reaches the F49 page (try again, or pay in cash).
    public async Task<PayStart> StartAsync(string? orderToken, CancellationToken cancellationToken = default)
    {
        if (!IsOn || !Security.SecretToken.IsWellFormed(orderToken))
        {
            return new PayStart(StartOutcome.NotEligible);
        }

        var order = await db.Orders.AsNoTracking().Where(o => o.Token == orderToken)
            .Select(o => new { o.Id, o.TotalVnd, o.PaymentMethod }).SingleOrDefaultAsync(cancellationToken);
        if (order is null || order.PaymentMethod != PaymentMethod.ZaloPay)
        {
            return new PayStart(StartOutcome.NotEligible);
        }

        var attempt = AppTransId.New(limits.Today, order.Id, clock.GetUtcNow());
        var recorded = await db.Orders
            .Where(o => o.Id == order.Id && o.PaymentMethod == PaymentMethod.ZaloPay && o.Status != OrderStatus.Cancelled
                && (o.PaymentStatus == PaymentStatus.Pending || o.PaymentStatus == PaymentStatus.Failed))
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.AppTransId, attempt).SetProperty(o => o.PaymentStatus, PaymentStatus.Pending), cancellationToken);
        if (recorded == 0)
        {
            return new PayStart(StartOutcome.NotEligible);
        }

        string? url = null;
        try
        {
            var created = await gateway!.CreateAsync(
                attempt, order.TotalVnd, $"Peekbox don hang #{order.Id}",   // STAGING EXPERIMENT: Bloomy's style ("Bloomy don hang #12")
                site.BaseUrl + SiteLinks.ZaloPayCallbackPath, (int)settings.UnpaidHold.TotalSeconds, cancellationToken);
            // The answer's codes, for finding out why a payment page fails (never the link, a key or anything of the buyer).
            logger.LogInformation("ZaloPay create answered for order {OrderId}: return_code {ReturnCode}, sub_return_code {SubReturnCode}, message {Message}, sub_message {SubMessage}",
                order.Id, created.ReturnCode, created.SubReturnCode, created.Message, created.SubMessage);
            if (created.Succeeded)
            {
                url = created.OrderUrl;
            }
            else
            {
                logger.LogWarning("ZaloPay refused to create the payment of order {OrderId}: return_code {Code}, {Message}", order.Id, created.ReturnCode, created.Message);
            }
        }
        catch (ZaloPayUnavailableException ex)
        {
            logger.LogWarning("ZaloPay create failed for order {OrderId}: {Reason}", order.Id, ex.Message);
        }

        if (url is not null)
        {
            return new PayStart(StartOutcome.Started, url);
        }

        await db.Orders.Where(o => o.Id == order.Id && o.AppTransId == attempt && o.PaymentStatus == PaymentStatus.Pending)
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.PaymentStatus, PaymentStatus.Failed), cancellationToken);
        return new PayStart(StartOutcome.Unavailable);
    }

    // Asks ZaloPay (/v2/query) about the latest attempt and marks the order paid only on what ZaloPay says: paid, finished, and
    // for exactly the order's total. Never on a click alone.
    public async Task<PayCheck> ConfirmAsync(string? orderToken, CancellationToken cancellationToken = default)
    {
        if (!IsOn || !Security.SecretToken.IsWellFormed(orderToken))
        {
            return PayCheck.NotEligible;
        }

        var id = await db.Orders.AsNoTracking().Where(o => o.Token == orderToken).Select(o => (int?)o.Id).SingleOrDefaultAsync(cancellationToken);
        return id is { } found ? await ConfirmAsync(found, cancellationToken) : PayCheck.NotEligible;
    }

    public async Task<PayCheck> ConfirmAsync(int orderId, CancellationToken cancellationToken = default)
    {
        if (!IsOn)
        {
            return PayCheck.NotEligible;
        }

        var order = await db.Orders.AsNoTracking().Where(o => o.Id == orderId && o.PaymentMethod == PaymentMethod.ZaloPay)
            .Select(o => new { o.TotalVnd, o.PaymentStatus, o.AppTransId }).SingleOrDefaultAsync(cancellationToken);
        if (order is null || order.AppTransId is null || order.PaymentStatus == PaymentStatus.Refunded)
        {
            return PayCheck.NotEligible;
        }

        if (order.PaymentStatus == PaymentStatus.Paid)
        {
            return PayCheck.Paid;
        }

        ZaloPayQueried queried;
        try
        {
            queried = await gateway!.QueryAsync(order.AppTransId, cancellationToken);
        }
        catch (ZaloPayUnavailableException ex)
        {
            logger.LogWarning("ZaloPay query failed for order {OrderId}: {Reason}", orderId, ex.Message);
            return PayCheck.Unavailable;
        }

        logger.LogInformation("ZaloPay query answered for order {OrderId}: return_code {ReturnCode}, sub_return_code {SubReturnCode}, is_processing {IsProcessing}, message {Message}, sub_message {SubMessage}",
            orderId, queried.ReturnCode, queried.SubReturnCode, queried.IsProcessing, queried.Message, queried.SubMessage);
        if (queried.Paid && !queried.IsProcessing && queried.Amount == order.TotalVnd)
        {
            await MarkPaidAsync(orderId, queried.ZpTransId, cancellationToken);
            return PayCheck.Paid;
        }

        if (queried.Paid && queried.Amount != order.TotalVnd)
        {
            logger.LogError("ZaloPay says order {OrderId} was paid, but {Paid} instead of {Total}: not marked paid.", orderId, queried.Amount, order.TotalVnd);
        }

        return PayCheck.NotYet;
    }

    // The only place an order becomes paid. True when this call made the change.
    public async Task<bool> MarkPaidAsync(int orderId, string? zpTransId, CancellationToken cancellationToken = default)
    {
        var zp = zpTransId is { Length: > 0 and <= 40 } ? zpTransId : null;
        return await db.Orders
            .Where(o => o.Id == orderId && o.PaymentMethod == PaymentMethod.ZaloPay
                && (o.PaymentStatus == PaymentStatus.Pending || o.PaymentStatus == PaymentStatus.Failed))
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.PaymentStatus, PaymentStatus.Paid).SetProperty(o => o.ZpTransId, zp), cancellationToken) == 1;
    }

    // ZaloPay's callback. The signature is checked first and in constant time; nothing is read from a body that fails it. A
    // correctly signed body we cannot use is answered "-1" (do not send again); only a failure of ours (the exception the caller
    // sees) is "0" (send again). An unknown id is answered "1", since sending it again would not make the order appear.
    // Unlike Bloomy, an attempt that is no longer the latest still finds its order: the order number is inside the id. Without
    // that, a customer who paid the first link and then asked for a new one would pay and never be marked paid.
    public async Task<CallbackAnswer> HandleCallbackAsync(string? data, string? mac, CancellationToken cancellationToken = default)
    {
        if (settings.ZaloPay is not { } options)
        {
            return new CallbackAnswer(-1, "payments are not on");
        }

        if (string.IsNullOrEmpty(data) || string.IsNullOrEmpty(mac))
        {
            return new CallbackAnswer(-1, "invalid request");
        }

        if (!ZaloPaySigner.CallbackIsValid(options, data, mac))
        {
            return new CallbackAnswer(-1, "mac not equal");
        }

        string? attempt;
        long amount;
        string? zpTransId;
        try
        {
            using var json = JsonDocument.Parse(data);
            var root = json.RootElement;
            attempt = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("app_trans_id", out var a) && a.ValueKind == JsonValueKind.String ? a.GetString() : null;
            amount = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("amount", out var m) && m.ValueKind == JsonValueKind.Number && m.TryGetInt64(out var n) ? n : -1;
            zpTransId = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("zp_trans_id", out var z)
                ? z.ValueKind == JsonValueKind.String ? z.GetString() : z.ValueKind == JsonValueKind.Number ? z.GetRawText() : null
                : null;
        }
        catch (JsonException)
        {
            return new CallbackAnswer(-1, "invalid data");
        }

        if (string.IsNullOrEmpty(attempt) || attempt.Length > AppTransId.MaxLength || amount < 0)
        {
            return new CallbackAnswer(-1, "invalid data");
        }

        var order = await db.Orders.AsNoTracking().Where(o => o.AppTransId == attempt)
            .Select(o => new { o.Id, o.TotalVnd }).SingleOrDefaultAsync(cancellationToken);
        if (order is null && AttemptOrderId().Match(attempt) is { Success: true } match
            && int.TryParse(match.Groups[1].ValueSpan, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var orderId))
        {
            order = await db.Orders.AsNoTracking().Where(o => o.Id == orderId && o.AppTransId != null)
                .Select(o => new { o.Id, o.TotalVnd }).SingleOrDefaultAsync(cancellationToken);
        }

        if (order is null)
        {
            logger.LogError("ZaloPay callback for a payment attempt that matches no order: {Attempt}", attempt);
            return new CallbackAnswer(1, "success");
        }

        if (amount != order.TotalVnd)
        {
            logger.LogError("ZaloPay callback amount mismatch for order {OrderId}: {Got} instead of {Expected}", order.Id, amount, order.TotalVnd);
            return new CallbackAnswer(-1, "amount mismatch");
        }

        await MarkPaidAsync(order.Id, zpTransId, cancellationToken);   // safe on every repeat
        return new CallbackAnswer(1, "success");
    }

    [GeneratedRegex(@"^\d{6}_" + AppTransId.Mark + @"(\d{1,9})_\d{1,15}$")]
    private static partial Regex AttemptOrderId();
}
