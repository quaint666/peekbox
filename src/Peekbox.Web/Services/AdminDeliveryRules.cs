using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Peekbox.Web.Data;

namespace Peekbox.Web.Services;

// The boxes of the general rule form, as typed. Cutoff is "HH:mm" or empty for none.
public sealed record DeliveryRuleForm(string? MinDaysAhead, string? Cutoff);

// The boxes of a special day's form. Kind is "closed", "limited" or "open"; Limit is read only for "limited".
public sealed record DeliveryDayForm(string? Date, string? Kind, string? Limit, string? Note);

public sealed record DeliveryDayRow(DeliveryDay Day, int OrdersTaken);

public sealed record DeliveryRulesSaveResult(bool Saved, IReadOnlyList<string> Problems, string Summary = "", int OrdersOnDay = 0);

// The delivery limits of the admin (wave 4a; Manager and Owner): the general rule (days ahead, the time of day after which an order
// counts as the next day's) and the days with their own rule (closed, limited, or open with a note). Orders already placed are never
// touched by a rule; the screen says how many a day already holds when it is closed or limited.
public sealed class AdminDeliveryRules(PeekboxDbContext db, SettingsStore store, BuilderLimits limits, TimeProvider clock)
{
    public const int ListLimit = 400;

    public DeliveryRuleInfo Rule => store.Current.Rule;

    // Days from today on (a past day's rule no longer does anything), nearest first, with how many orders each already holds.
    public async Task<IReadOnlyList<DeliveryDayRow>> DaysAsync(CancellationToken cancellationToken = default)
    {
        var today = limits.Today;
        var days = await db.DeliveryDays.AsNoTracking().Where(d => d.Date >= today).OrderBy(d => d.Date).Take(ListLimit).ToListAsync(cancellationToken);
        var dates = days.Select(d => d.Date).ToList();
        var taken = await db.Orders.AsNoTracking().Where(o => o.Status != OrderStatus.Cancelled && dates.Contains(o.DeliveryDate))
            .GroupBy(o => o.DeliveryDate).Select(g => new { Date = g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Date, g => g.Count, cancellationToken);
        return days.Select(d => new DeliveryDayRow(d, taken.GetValueOrDefault(d.Date))).ToList();
    }

    public async Task<DeliveryRulesSaveResult> SaveRuleAsync(DeliveryRuleForm form, CancellationToken cancellationToken = default)
    {
        var problems = new List<string>();
        var days = AdminInput.Number(form.MinDaysAhead, 1, DeliveryRule.MaxMinDaysAhead);
        if (days is null)
        {
            problems.Add($"Số ngày đặt trước là số nguyên từ 1 đến {DeliveryRule.MaxMinDaysAhead}.");
        }

        TimeOnly? cutoff = null;
        if (!string.IsNullOrWhiteSpace(form.Cutoff))
        {
            if (TimeOnly.TryParseExact(form.Cutoff.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
            {
                cutoff = time;
            }
            else
            {
                problems.Add("Giờ chốt đơn phải có dạng giờ:phút (ví dụ 17:00), hoặc để trống nếu không có.");
            }
        }

        if (problems.Count > 0)
        {
            return new DeliveryRulesSaveResult(false, problems);
        }

        var now = clock.GetUtcNow();
        var minDays = (int)days!.Value;
        var was = store.Current.Rule;
        async Task<int> UpdateAsync() => await db.DeliveryRules.Where(r => r.Id == DeliveryRule.SingleId).ExecuteUpdateAsync(s => s
            .SetProperty(r => r.MinDaysAhead, minDays).SetProperty(r => r.CutoffTime, cutoff).SetProperty(r => r.UpdatedAt, now), cancellationToken);

        if (await UpdateAsync() == 0)
        {
            var row = new DeliveryRule { MinDaysAhead = minDays, CutoffTime = cutoff, UpdatedAt = now };
            db.DeliveryRules.Add(row);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                db.Entry(row).State = EntityState.Detached;
                await UpdateAsync();
            }
        }

        await store.RefreshAsync(ct => db.DeliveryRules.AsNoTracking().SingleAsync(r => r.Id == DeliveryRule.SingleId, ct), store.Replace, cancellationToken);
        var summary = $"đặt trước {was.MinDaysAhead} → {minDays} ngày; giờ chốt {Clock(was.Cutoff)} → {Clock(cutoff)}";
        return new DeliveryRulesSaveResult(true, [], summary);
    }

    public async Task<DeliveryRulesSaveResult> SaveDayAsync(DeliveryDayForm form, CancellationToken cancellationToken = default)
    {
        var problems = new List<string>();
        DateOnly date = default;
        if (!DateOnly.TryParseExact(form.Date?.Trim(), BuilderLimits.DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
        {
            problems.Add("Chọn một ngày hợp lệ.");
        }
        else if (date < limits.Today || date > limits.Latest)
        {
            problems.Add("Ngày phải từ hôm nay đến một năm tới.");
        }

        var kind = form.Kind?.Trim().ToLowerInvariant() switch
        {
            "closed" => DeliveryDayKind.Closed,
            "limited" => DeliveryDayKind.Limited,
            "open" => DeliveryDayKind.Open,
            _ => (DeliveryDayKind?)null,
        };
        if (kind is null)
        {
            problems.Add("Chọn tình trạng của ngày: đóng, giới hạn hoặc mở.");
        }

        int? limit = null;
        if (kind == DeliveryDayKind.Limited)
        {
            if (AdminInput.Number(form.Limit, 1, DeliveryDay.MaxLimit) is { } number)
            {
                limit = (int)number;
            }
            else
            {
                problems.Add($"Số đơn tối đa trong ngày là số nguyên từ 1 đến {DeliveryDay.MaxLimit}.");
            }
        }

        var note = form.Note?.Trim() ?? "";
        if (note.Length > DeliveryDay.NoteMaxLength)
        {
            problems.Add($"Ghi chú tối đa {DeliveryDay.NoteMaxLength} ký tự.");
        }

        if (problems.Count > 0)
        {
            return new DeliveryRulesSaveResult(false, problems);
        }

        var now = clock.GetUtcNow();
        var noteOrNull = note.Length == 0 ? null : note;
        async Task<int> UpdateAsync() => await db.DeliveryDays.Where(d => d.Date == date).ExecuteUpdateAsync(s => s
            .SetProperty(d => d.Kind, kind!.Value).SetProperty(d => d.Limit, limit).SetProperty(d => d.Note, noteOrNull).SetProperty(d => d.UpdatedAt, now), cancellationToken);

        if (await UpdateAsync() == 0)
        {
            var row = new DeliveryDay { Date = date, Kind = kind!.Value, Limit = limit, Note = noteOrNull, UpdatedAt = now };
            db.DeliveryDays.Add(row);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                db.Entry(row).State = EntityState.Detached;
                await UpdateAsync();
            }
        }

        var taken = await db.Orders.CountAsync(o => o.Status != OrderStatus.Cancelled && o.DeliveryDate == date, cancellationToken);
        var label = kind == DeliveryDayKind.Limited ? $"giới hạn {limit} đơn" : kind == DeliveryDayKind.Closed ? "đóng" : "mở";
        return new DeliveryRulesSaveResult(true, [], $"{Formatting.VnDate.Day(date)}: {label}", taken);
    }

    // True when a rule for that date existed.
    public async Task<bool> DeleteDayAsync(string? date, CancellationToken cancellationToken = default) =>
        DateOnly.TryParseExact(date?.Trim(), BuilderLimits.DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
        && await db.DeliveryDays.Where(d => d.Date == day).ExecuteDeleteAsync(cancellationToken) == 1;

    public static string Clock(TimeOnly? time) => time is { } t ? t.ToString("HH:mm", CultureInfo.InvariantCulture) : "không có";
}
