using Microsoft.EntityFrameworkCore;
using Npgsql;
using Peekbox.Web.Data;

namespace Peekbox.Web.Services;

// One line of the list. State is what CouponRules says about the code today, leaving the minimum out of it.
public sealed record AdminCouponRow(int Id, string Code, string Label, DateOnly? ValidFrom, DateOnly? ValidTo, int Uses, int? MaxUses, CouponProblem State);

// The boxes of the form, as typed. Kind is "percent" or "fixed"; Code is used only when a coupon is made (a code never changes).
public sealed record AdminCouponForm(string? Code, string? Kind, string? Value, string? MinGoods, string? From, string? To, string? MaxUses);

public enum CouponSave { Saved, NotFound, Invalid }

public sealed record CouponSaveResult(CouponSave Outcome, IReadOnlyList<string> Problems, int Id = 0, string Summary = "");

// The coupons of the admin (F59; Manager and Owner). A code is made and edited, never deleted: orders keep the code they used.
// An edit never writes the use counter, so a use taken by an order in the same moment is not lost.
public sealed class AdminCoupons(PeekboxDbContext db, BuilderLimits limits)
{
    public const int ListLimit = 200;

    public const long MaxFixedVnd = 100_000_000;

    public const long MaxMinGoodsVnd = 1_000_000_000;

    public const int MaxUsesLimit = 1_000_000;

    // Letters, digits, - and _ ; 3 to CodeMaxLength characters. The visitor's box is normalised the same way (CouponRules.Normalize).
    public static bool CodeIsValid(string code) =>
        code.Length is >= 3 and <= Coupon.CodeMaxLength && code.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    public async Task<IReadOnlyList<AdminCouponRow>> ListAsync(CancellationToken cancellationToken = default)
    {
        var today = limits.Today;
        var coupons = await db.Coupons.AsNoTracking().OrderByDescending(c => c.Id).Take(ListLimit).ToListAsync(cancellationToken);
        return coupons.Select(c => new AdminCouponRow(
            c.Id, c.Code, CouponRules.Label(c), c.ValidFrom, c.ValidTo, c.Uses, c.MaxUses, CouponRules.Check(c, long.MaxValue, today))).ToList();
    }

    public Task<Coupon?> FindAsync(int id, CancellationToken cancellationToken = default) =>
        db.Coupons.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, cancellationToken);

    // id 0 makes a new coupon; another id edits that one.
    public async Task<CouponSaveResult> SaveAsync(int id, AdminCouponForm form, CancellationToken cancellationToken = default)
    {
        var problems = new List<string>();
        var code = "";
        if (id == 0)
        {
            code = CouponRules.Normalize(form.Code);
            if (!CodeIsValid(code))
            {
                problems.Add($"Mã gồm 3 đến {Coupon.CodeMaxLength} ký tự: chữ, số, dấu - hoặc _.");
            }
        }

        var kind = form.Kind?.Trim().ToLowerInvariant() switch { "percent" => CouponKind.Percent, "fixed" => CouponKind.Fixed, _ => (CouponKind?)null };
        long value = 0;
        if (kind is null)
        {
            problems.Add("Chọn loại giảm giá: phần trăm hoặc số tiền.");
        }
        else if (AdminInput.Number(form.Value, 1, kind == CouponKind.Percent ? 100 : MaxFixedVnd) is { } v)
        {
            value = v;
        }
        else
        {
            problems.Add(kind == CouponKind.Percent ? "Mức giảm là số nguyên từ 1 đến 100 (%)." : $"Mức giảm là số tiền nguyên từ 1 đến {AdminInput.Thousands(MaxFixedVnd)} đồng.");
        }

        var minGoods = 0L;
        if (!string.IsNullOrWhiteSpace(form.MinGoods))
        {
            if (AdminInput.Number(form.MinGoods, 0, MaxMinGoodsVnd) is { } m)
            {
                minGoods = m;
            }
            else
            {
                problems.Add($"Tiền hàng tối thiểu là số tiền nguyên từ 0 đến {AdminInput.Thousands(MaxMinGoodsVnd)} đồng, hoặc để trống.");
            }
        }

        var from = AdminInput.Date(form.From, "Ngày bắt đầu", problems);
        var to = AdminInput.Date(form.To, "Ngày hết hạn", problems);
        if (from is { } f && to is { } t && t < f)
        {
            problems.Add("Ngày hết hạn không được trước ngày bắt đầu.");
        }

        int? maxUses = null;
        if (!string.IsNullOrWhiteSpace(form.MaxUses))
        {
            if (AdminInput.Number(form.MaxUses, 1, MaxUsesLimit) is { } u)
            {
                maxUses = (int)u;
            }
            else
            {
                problems.Add($"Số lượt dùng tối đa là số nguyên từ 1 đến {AdminInput.Thousands(MaxUsesLimit)}, hoặc để trống (không giới hạn).");
            }
        }

        if (problems.Count > 0)
        {
            return new CouponSaveResult(CouponSave.Invalid, problems);
        }

        if (id == 0)
        {
            var coupon = new Coupon { Code = code, Kind = kind!.Value, Value = value, MinGoodsVnd = minGoods, ValidFrom = from, ValidTo = to, MaxUses = maxUses };
            db.Coupons.Add(coupon);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                db.Entry(coupon).State = EntityState.Detached;
                return new CouponSaveResult(CouponSave.Invalid, [$"Đã có mã {code}. Chọn mã khác."]);
            }

            return new CouponSaveResult(CouponSave.Saved, [], coupon.Id, $"{code}: {CouponRules.Label(coupon)}");
        }

        var old = await db.Coupons.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, cancellationToken);
        var rows = await db.Coupons.Where(c => c.Id == id).ExecuteUpdateAsync(s => s
            .SetProperty(c => c.Kind, kind!.Value).SetProperty(c => c.Value, value).SetProperty(c => c.MinGoodsVnd, minGoods)
            .SetProperty(c => c.ValidFrom, from).SetProperty(c => c.ValidTo, to).SetProperty(c => c.MaxUses, maxUses), cancellationToken);
        var changes = new List<string>();
        if (old is not null)
        {
            if (old.Kind != kind || old.Value != value) { changes.Add($"mức giảm {CouponRules.Label(old)} → {CouponRules.Label(new Coupon { Code = old.Code, Kind = kind!.Value, Value = value })}"); }
            if (old.MinGoodsVnd != minGoods) { changes.Add($"tối thiểu {Formatting.Vnd.Format(old.MinGoodsVnd)} → {Formatting.Vnd.Format(minGoods)}"); }
            if (old.ValidFrom != from) { changes.Add("ngày bắt đầu"); }
            if (old.ValidTo != to) { changes.Add("ngày hết hạn"); }
            if (old.MaxUses != maxUses) { changes.Add($"lượt tối đa {old.MaxUses?.ToString() ?? "không giới hạn"} → {maxUses?.ToString() ?? "không giới hạn"}"); }
        }

        return new CouponSaveResult(rows == 1 ? CouponSave.Saved : CouponSave.NotFound, [], id, old is null || changes.Count == 0 ? "" : $"{old.Code}: {string.Join("; ", changes)}");
    }

    // The words of the state column.
    public static string StateLabel(CouponProblem state) => state switch
    {
        CouponProblem.NotStarted => "Chưa bắt đầu",
        CouponProblem.Expired => "Hết hạn",
        CouponProblem.UsedUp => "Hết lượt",
        _ => "Đang dùng",
    };
}
