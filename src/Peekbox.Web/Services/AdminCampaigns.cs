using Microsoft.EntityFrameworkCore;
using Peekbox.Web.Data;

namespace Peekbox.Web.Services;

public enum CampaignState { Upcoming, Running, Over }

public sealed record AdminCampaignRow(Campaign Campaign, CampaignState State);

// The boxes of the form, as typed. Banner and Accent may be empty: the occasion's own line and accent are used then.
public sealed record AdminCampaignForm(string? Occasion, string? Name, string? Banner, string? Start, string? End, string? DeliverUntil, string? Accent);

public enum CampaignSave { Saved, NotFound, Invalid }

public sealed record CampaignSaveResult(CampaignSave Outcome, IReadOnlyList<string> Problems, int Id = 0, string Summary = "");

// The six accents of components.css and the words the form shows for them.
public static class CampaignAccents
{
    public static readonly IReadOnlyList<(string Key, string Label)> All =
    [
        ("tet", "Đỏ (Tết)"), ("valentine", "Hồng (Valentine)"), ("women", "Tím hồng (Ngày Phụ nữ)"),
        ("midautumn", "Vàng (Trung thu)"), ("teachers", "Xanh (20/11)"), ("christmas", "Xanh lá (Giáng sinh)"),
    ];
}

// The campaigns of the admin (wave 4a; Manager and Owner), reduced from mockup 04: dates, banner line, accent and the last delivery
// day. A save or a delete puts the new list into the SettingsStore, so the banner and the delivery cap change on the next request.
public sealed class AdminCampaigns(PeekboxDbContext db, SettingsStore store, BuilderLimits limits, TimeProvider clock)
{
    public const int ListLimit = 200;

    public static IReadOnlyList<SeedOccasion> Occasions() => SettingsStore.Occasions.Value.Values.ToList();

    public static string StateLabel(CampaignState state) => state switch
    {
        CampaignState.Running => "Đang chạy",
        CampaignState.Upcoming => "Sắp tới",
        _ => "Đã kết thúc",
    };

    public async Task<IReadOnlyList<AdminCampaignRow>> ListAsync(CancellationToken cancellationToken = default)
    {
        var today = limits.Today;
        var rows = await db.Campaigns.AsNoTracking().OrderByDescending(c => c.StartDate).ThenByDescending(c => c.Id).Take(ListLimit).ToListAsync(cancellationToken);
        return rows.Select(c => new AdminCampaignRow(c, c.EndDate < today ? CampaignState.Over : c.StartDate > today ? CampaignState.Upcoming : CampaignState.Running)).ToList();
    }

    public Task<Campaign?> FindAsync(int id, CancellationToken cancellationToken = default) =>
        db.Campaigns.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, cancellationToken);

    // id 0 makes a campaign; another id edits that one.
    public async Task<CampaignSaveResult> SaveAsync(int id, AdminCampaignForm form, CancellationToken cancellationToken = default)
    {
        var problems = new List<string>();
        SeedOccasion? occasion = null;
        if (form.Occasion is null || !SettingsStore.Occasions.Value.TryGetValue(form.Occasion.Trim(), out occasion))
        {
            problems.Add("Chọn dịp từ danh sách.");
        }

        var name = AdminInput.Required(form.Name, Campaign.NameMaxLength, "Tên chiến dịch", problems);

        var banner = form.Banner?.Trim() ?? "";
        if (banner.Length > Campaign.BannerMaxLength)
        {
            problems.Add($"Dải thông báo tối đa {Campaign.BannerMaxLength} ký tự.");
        }
        else if (banner.Length == 0 && occasion is not null)
        {
            banner = occasion.Banner.Trim();
        }

        var accent = form.Accent?.Trim() ?? "";
        if (accent.Length == 0 && occasion is not null)
        {
            accent = occasion.Accent;
        }
        else if (CampaignAccents.All.All(a => a.Key != accent))
        {
            problems.Add("Chọn màu nhấn từ danh sách.");
        }

        var start = AdminInput.Date(form.Start, "Ngày bắt đầu", problems);
        var end = AdminInput.Date(form.End, "Ngày kết thúc", problems);
        if (start is null && string.IsNullOrWhiteSpace(form.Start)) { problems.Add("Nhập ngày bắt đầu."); }
        if (end is null && string.IsNullOrWhiteSpace(form.End)) { problems.Add("Nhập ngày kết thúc."); }
        if (start is { } s && end is { } e && e < s)
        {
            problems.Add("Ngày kết thúc không được trước ngày bắt đầu.");
        }

        var deliverUntil = AdminInput.Date(form.DeliverUntil, "Ngày giao hàng cuối", problems);
        if (deliverUntil is { } until && start is { } from && until < from)
        {
            problems.Add("Ngày giao hàng cuối không được trước ngày bắt đầu.");
        }

        if (problems.Count > 0)
        {
            return new CampaignSaveResult(CampaignSave.Invalid, problems);
        }

        var now = clock.GetUtcNow();
        int savedId;
        if (id == 0)
        {
            var campaign = new Campaign
            {
                OccasionId = occasion!.Id, Name = name, BannerText = banner, StartDate = start!.Value, EndDate = end!.Value,
                DeliverUntil = deliverUntil, Accent = accent, UpdatedAt = now,
            };
            db.Campaigns.Add(campaign);
            await db.SaveChangesAsync(cancellationToken);
            savedId = campaign.Id;
        }
        else
        {
            var rows = await db.Campaigns.Where(c => c.Id == id).ExecuteUpdateAsync(s => s
                .SetProperty(c => c.OccasionId, occasion!.Id).SetProperty(c => c.Name, name).SetProperty(c => c.BannerText, banner)
                .SetProperty(c => c.StartDate, start!.Value).SetProperty(c => c.EndDate, end!.Value).SetProperty(c => c.DeliverUntil, deliverUntil)
                .SetProperty(c => c.Accent, accent).SetProperty(c => c.UpdatedAt, now), cancellationToken);
            if (rows == 0)
            {
                return new CampaignSaveResult(CampaignSave.NotFound, []);
            }

            savedId = id;
        }

        await RefreshAsync(cancellationToken);
        return new CampaignSaveResult(CampaignSave.Saved, [], savedId,
            $"{name}: {Formatting.VnDate.Day(start!.Value)} – {Formatting.VnDate.Day(end!.Value)}{(deliverUntil is { } d ? $", giao đến {Formatting.VnDate.Day(d)}" : "")}");
    }

    // The name of the deleted campaign, or null when there was none.
    public async Task<string?> DeleteAsync(int id, CancellationToken cancellationToken = default)
    {
        var name = await db.Campaigns.AsNoTracking().Where(c => c.Id == id).Select(c => c.Name).SingleOrDefaultAsync(cancellationToken);
        if (name is null || await db.Campaigns.Where(c => c.Id == id).ExecuteDeleteAsync(cancellationToken) == 0)
        {
            return null;
        }

        await RefreshAsync(cancellationToken);
        return name;
    }

    private Task RefreshAsync(CancellationToken cancellationToken) =>
        store.RefreshAsync(ct => db.Campaigns.AsNoTracking().ToListAsync(ct), store.Replace, cancellationToken);
}
