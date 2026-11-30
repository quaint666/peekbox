using Peekbox.Web.Security.Admin;

namespace Peekbox.Web.Navigation;

// One screen in the admin's menu (the sidebar on a wide screen, the row of pills on a phone). Roles lists who sees it; the
// server checks the role again on the screen itself, so a hidden link is only tidiness.
public sealed record AdminNavItem(string Key, string Label, string Href, IReadOnlyList<string> Roles);

// The admin's menu, in the order of the mockups. Only the screens that exist are listed: each new screen adds its line here.
public static class AdminNav
{
    private static readonly IReadOnlyList<string> Everyone = AdminRoles.All;

    public static readonly AdminNavItem Orders = new("orders", "Đơn hàng", SiteLinks.AdminOrdersPath, Everyone);

    public static readonly AdminNavItem Delivery = new("delivery", "Phiếu giao", SiteLinks.AdminDeliveryPath, Everyone);

    public static readonly AdminNavItem Items = new("items", "Món hàng", SiteLinks.AdminItemsPath, Everyone);

    public static readonly AdminNavItem Cutoffs = new("cutoffs", "Giới hạn giao", SiteLinks.AdminCutoffsPath, [AdminRoles.Owner, AdminRoles.Manager]);

    public static readonly AdminNavItem Campaigns = new("campaigns", "Chiến dịch", SiteLinks.AdminCampaignsPath, [AdminRoles.Owner, AdminRoles.Manager]);

    public static readonly AdminNavItem Reviews = new("reviews", "Đánh giá", SiteLinks.AdminReviewsPath, [AdminRoles.Owner, AdminRoles.Manager]);

    public static readonly AdminNavItem Stats = new("stats", "Thống kê", SiteLinks.AdminStatsPath, [AdminRoles.Owner, AdminRoles.Manager]);

    public static readonly AdminNavItem Coupons = new("coupons", "Mã giảm giá", SiteLinks.AdminCouponsPath, [AdminRoles.Owner, AdminRoles.Manager]);

    public static readonly AdminNavItem Users = new("users", "Nhân viên", SiteLinks.AdminUsersPath, [AdminRoles.Owner]);

    public static readonly AdminNavItem Settings = new("settings", "Cài đặt", SiteLinks.AdminSettingsPath, [AdminRoles.Owner]);

    public static readonly AdminNavItem Audit = new("audit", "Nhật ký", SiteLinks.AdminAuditPath, [AdminRoles.Owner]);

    public static readonly AdminNavItem Account = new("account", "Tài khoản", SiteLinks.AdminAccountPath, Everyone);

    public static readonly IReadOnlyList<AdminNavItem> All = [Orders, Delivery, Items, Cutoffs, Campaigns, Coupons, Reviews, Stats, Users, Settings, Audit, Account];

    public static IReadOnlyList<AdminNavItem> For(System.Security.Claims.ClaimsPrincipal user) =>
        All.Where(item => item.Roles.Any(user.IsInRole)).ToList();
}
