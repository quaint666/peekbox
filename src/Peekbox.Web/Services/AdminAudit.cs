using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Peekbox.Web.Data;

namespace Peekbox.Web.Services;

// The keys of the audit log's "Action" column, with the words the Owner's page shows for them.
public static class AuditActions
{
    public const string OrderStatus = "order.status";
    public const string OrderCancel = "order.cancel";
    public const string OrderEdit = "order.edit";
    public const string OrderReverify = "order.reverify";
    public const string OrderRefunded = "order.refunded";
    public const string ItemSave = "item.save";
    public const string CouponCreate = "coupon.create";
    public const string CouponSave = "coupon.save";
    public const string UserCreate = "user.create";
    public const string UserSave = "user.save";
    // A new password was set for a person (the line never holds it). Named "reset", not "password": a scanner reads the word as a secret being stored.
    public const string UserReset = "user.reset";
    public const string SettingsSave = "settings.save";
    public const string RulesSave = "rules.save";
    public const string DaySave = "day.save";
    public const string DayDelete = "day.delete";
    public const string CampaignSave = "campaign.save";
    public const string CampaignDelete = "campaign.delete";
    public const string CsvImport = "csv.import";
    public const string CsvExport = "csv.export";
    public const string ReviewDecide = "review.decide";
    public const string TotpChange = "totp.change";

    // Every key, for the filter menu.
    public static readonly IReadOnlyList<string> All =
    [
        OrderStatus, OrderCancel, OrderEdit, OrderReverify, OrderRefunded, ItemSave, CouponCreate, CouponSave, UserCreate, UserSave, UserReset,
        SettingsSave, RulesSave, DaySave, DayDelete, CampaignSave, CampaignDelete, CsvImport, CsvExport, ReviewDecide, TotpChange,
    ];

    public static string Label(string action) => action switch
    {
        OrderStatus => "Đổi trạng thái đơn",
        OrderCancel => "Huỷ đơn",
        OrderEdit => "Sửa mã vận đơn hoặc ghi chú",
        OrderReverify => "Kiểm tra lại thanh toán",
        OrderRefunded => "Ghi nhận hoàn tiền",
        ItemSave => "Sửa món hàng",
        CouponCreate => "Tạo mã giảm giá",
        CouponSave => "Sửa mã giảm giá",
        UserCreate => "Tạo tài khoản",
        UserSave => "Sửa tài khoản",
        UserReset => "Đặt mật khẩu mới",
        SettingsSave => "Lưu cài đặt",
        RulesSave => "Lưu quy tắc giao hàng",
        DaySave => "Lưu ngày đặc biệt",
        DayDelete => "Xóa ngày đặc biệt",
        CampaignSave => "Lưu chiến dịch",
        CampaignDelete => "Xóa chiến dịch",
        CsvImport => "Nhập CSV món hàng",
        CsvExport => "Xuất CSV món hàng",
        ReviewDecide => "Duyệt hoặc ẩn đánh giá",
        TotpChange => "Đổi xác thực 2 bước",
        _ => action,
    };
}

public sealed record AdminAuditFilter(string? Action, string? UserName);

public sealed record AdminAuditPage(IReadOnlyList<AdminAuditEntry> Rows, int Page, bool HasNext);

// The audit log (wave 4a): written after an admin change succeeded, read by the Owner. A line is one INSERT; a failure to write it
// does not undo the change (the change was already made, and a half-failed screen would be worse), so the code that calls it
// logs the error and goes on. Lines older than a year are deleted every day (the owner's retention, 2026-12-01).
public sealed class AdminAudit(PeekboxDbContext db, TimeProvider clock, ILogger<AdminAudit> logger)
{
    public const int PageSize = 50;

    public static readonly TimeSpan Keep = TimeSpan.FromDays(365);

    public async Task RecordAsync(ClaimsPrincipal user, string action, string target, string summary, CancellationToken cancellationToken = default)
    {
        try
        {
            _ = int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var userId);
            db.AdminAudit.Add(new AdminAuditEntry
            {
                At = clock.GetUtcNow(),
                UserId = userId,
                UserName = Cut(user.Identity?.Name ?? "?", AdminUser.UserNameMaxLength),
                Action = action,
                Target = Cut(target, 100),
                Summary = Cut(summary, AdminAuditEntry.SummaryMaxLength),
            });
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "The audit line for {Action} could not be written", action);
        }
    }

    public async Task<AdminAuditPage> ListAsync(AdminAuditFilter filter, int page, CancellationToken cancellationToken = default)
    {
        var lines = db.AdminAudit.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(filter.Action))
        {
            var action = filter.Action.Trim();
            lines = lines.Where(e => e.Action == action);
        }

        if (!string.IsNullOrWhiteSpace(filter.UserName))
        {
            var name = filter.UserName.Trim().ToUpperInvariant();
            lines = lines.Where(e => e.UserName.ToUpper() == name);
        }

        page = Math.Clamp(page, 1, 10_000);
        var rows = await lines.OrderByDescending(e => e.Id).Skip((page - 1) * PageSize).Take(PageSize + 1).ToListAsync(cancellationToken);
        return new AdminAuditPage(rows.Take(PageSize).ToList(), page, rows.Count > PageSize);
    }

    public Task<int> PurgeAsync(CancellationToken cancellationToken = default)
    {
        var cutoff = clock.GetUtcNow() - Keep;
        return db.AdminAudit.Where(e => e.At < cutoff).ExecuteDeleteAsync(cancellationToken);
    }

    private static string Cut(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";
}
