namespace Peekbox.Web.Navigation;

// One link on the site: where it goes and what it says.
public sealed record SiteLink(string Key, string Href, string Label);

// The links of the header and footer, written once.
public static class SiteLinks
{
    // The addresses of the pages built so far. The routes ([HttpGet(SiteLinks.BuilderPath)]) and the links both read
    // these, so a page cannot move without its links moving with it.
    public const string HomePath = "/";
    public const string BuilderPath = "/builder";
    public const string CartPath = "/cart";
    public const string TrackPath = "/track";
    public const string AboutPath = "/about";
    public const string LegalPath = "/legal";
    public const string BlogPath = "/blog";

    // The health check (Program.cs): not a page, so no link or route test lists it.
    public const string HealthPath = "/healthz";

    // What a search engine reads (wave 6); see Services/SiteIndex.cs.
    public const string RobotsPath = "/robots.txt";
    public const string SitemapPath = "/sitemap.xml";

    // The page shown after an unexpected error. Only the exception handler opens it; a direct visit is a 404.
    public const string ErrorPath = "/error";

    // The "page not found" page (F09). Only the status-code middleware opens it, for every unknown address; a direct
    // visit answers 404 too.
    public const string NotFoundPath = "/not-found";

    // The places the About and Legal pages are jumped to (F54, F55): the ids of the headings, written once for the links and the views.
    public const string CommitmentsAnchor = "cam-ket";
    public const string TermsAnchor = "dieu-khoan";
    public const string PrivacyAnchor = "bao-mat";

    public static readonly SiteLink Home = new("home", HomePath, "Trang chủ");
    public static readonly SiteLink Builder = new("builder", BuilderPath, "Tạo hộp quà");
    // "Dịp" has no page of its own: the link goes to the six cards on the home page, and the header's menu under it lists the six occasion pages.
    public static readonly SiteLink Occasions = new("occasions", HomePath + Anchors.Link(Anchors.Occasions), "Dịp");
    public static readonly SiteLink About = new("about", AboutPath, "Giới thiệu");
    // Not in the menu or the footer (the commitments are a part of the About page, owner 2026-11-21); the home page's "Xem cam kết" button uses it.
    public static readonly SiteLink Blog = new("blog", BlogPath, "Blog");
    public static readonly SiteLink Terms = new("terms", LegalPath + "#" + TermsAnchor, "Điều khoản");
    public static readonly SiteLink Privacy = new("privacy", LegalPath + "#" + PrivacyAnchor, "Chính sách bảo mật");
    public static readonly SiteLink Cart = new("cart", CartPath, "Giỏ hàng");
    public static readonly SiteLink Track = new("track", TrackPath, "Tra cứu đơn hàng");

    // One blog post (/blog/doc-han-su-dung-tren-bao-bi); the slug is the one in the post's own file.
    public static string BlogPost(string slug) => $"{BlogPath}/{Uri.EscapeDataString(slug)}";

    // The page of one item (/items/tra-sen), written once for the cards, the item page and the redirect after adding.
    public const string ItemsPath = "/items";

    public static string Item(string slug) => $"{ItemsPath}/{Uri.EscapeDataString(slug)}";

    // Step 4 of the builder, the review page (F34 to F36).
    public const string ReviewPath = "/builder/review";

    // "Bỏ món hết hạn" on the review page (POST).
    public const string ReviewDropLatePath = ReviewPath + "/bo-mon-het-han";

    // Step 2 of the builder, choosing the items (2026-12-19 redesign: step 1, the budget and the date, stays on BuilderPath).
    public const string BuilderItemsPath = "/builder/chon-mon";

    // The builder's forms: "Thêm", − and + and "Bỏ món này" (F20, F35), and step 3, the packaging (F33). The budget
    // card posts to BuilderPath.
    public const string QuantityPath = "/builder/quantity";

    // The amount form's address when it should not go back to the list (the item page, the review page, the cart).
    // "Bỏ món hết hạn" (the late alert): the review page is where it goes back to unless the address says the cart.
    public static string DropLate(ReturnTo back) => back == ReturnTo.Cart ? $"{ReviewDropLatePath}?from={back.Value()}" : ReviewDropLatePath;
    // Step 1 from an item page: the save returns to that item (BuilderController.Budget).
    public static string BuilderFromItem(string slug) => $"{BuilderPath}?from={ReturnTo.Item.Value()}&on={Uri.EscapeDataString(slug)}";

    public static string Quantity(ReturnTo back) => back == ReturnTo.Builder ? QuantityPath : $"{QuantityPath}?from={back.Value()}";

    // On the item page, the add form of a related item: "on" is the page to come back to (an item's slug, checked by the controller).
    public static string QuantityOnItem(string onSlug) => $"{QuantityPath}?from=item&on={Uri.EscapeDataString(onSlug)}";

    public const string PackagingPath = "/builder/packaging";

    // The cart's forms: "Thêm vào giỏ hàng" on the review page (F36) and "Xóa hộp" (F37).
    public const string CartAddPath = "/cart/add";

    public const string CartClearPath = "/cart/clear";

    // F38: apply a discount code in the cart, and take it off.
    public const string CartCouponPath = "/cart/coupon";

    public const string CartCouponRemovePath = "/cart/coupon/remove";

    // Checkout (F41 to F48) and the page an item that ran short meanwhile leads to (F50).
    public const string CheckoutPath = "/checkout";

    public const string SoldOutPath = "/checkout/soldout";

    // The confirmation page of one order, opened by its secret token (F51).
    public const string OrdersPath = "/orders";

    public static string Order(string token) => $"{OrdersPath}/{Uri.EscapeDataString(token)}";

    // Wave 5: "Đặt lại hộp này" (POST), which puts an order's items in the visitor's box.
    public static string OrderAgain(string token) => $"{Order(token)}/again";

    // Wave 5: the delivery day as a calendar file (.ics).
    public static string OrderCalendar(string token) => $"{Order(token)}/delivery.ics";

    // F49: what to do when the ZaloPay payment of an order failed, and the two ways out (both POST).
    public static string OrderPayment(string token) => $"{Order(token)}/payment";

    public static string OrderPaymentRetry(string token) => $"{OrderPayment(token)}/retry";

    public static string OrderPaymentCash(string token) => $"{OrderPayment(token)}/cash";

    // ZaloPay (wave 2): the buttons on the order page (both POST), and the address ZaloPay calls when a payment is made.
    public static string OrderPaymentStart(string token) => $"{OrderPayment(token)}/start";

    public static string OrderPaymentVerify(string token) => $"{OrderPayment(token)}/verify";

    public const string ZaloPayCallbackPath = "/api/payments/zalopay/ipn";

    // The occasion pages (F15): /dip/tet, /dip/20-11, /dip/phu-nu. The id is the occasion's key in content/data/hampers.json.
    public const string OccasionsPath = "/dip";

    public static string Occasion(string id, long tier = 0, string? slug = null)
    {
        var query = new List<string>();
        if (tier != 0)
        {
            query.Add("ngan-sach=" + tier.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        if (slug is not null)
        {
            query.Add("hop=" + Uri.EscapeDataString(slug));
        }

        return $"{OccasionsPath}/{Uri.EscapeDataString(id)}" + (query.Count == 0 ? "" : "?" + string.Join('&', query));
    }

    // The page of one ready hamper (/hop/an-khang). "from" is the occasion the visitor came from, or "builder": it picks the
    // breadcrumb and where "Chọn hộp này" comes back to.
    public const string HampersPath = "/hop";

    public static string Hamper(string slug, string? from = null) =>
        $"{HampersPath}/{Uri.EscapeDataString(slug)}" + (from is null ? "" : $"?from={Uri.EscapeDataString(from)}");

    // "Chọn hộp này" on an occasion page.
    public const string UseHamperPath = "/dip/dung-hop";

    // Bloomy, the flower shop of the same team: the occasion pages link to it (decision 2026-11-17).
    public const string Bloomy = "https://bloomy.quaintshomelabdomain.uk";

    // The admin (M6). Not in the shop's menus or footer. /admin goes to the first screen of the menu, the orders.
    public const string AdminPath = "/admin";

    // F57: the orders of the admin, and the form of one order's panel (status, tracking code, note).
    public const string AdminOrdersPath = "/admin/orders";

    public static string AdminOrderSavePath(int id) => $"{AdminOrdersPath}/{id}/save";

    public static string AdminOrderReverifyPath(int id) => $"{AdminOrdersPath}/{id}/reverify";

    public static string AdminOrderRefundedPath(int id) => $"{AdminOrdersPath}/{id}/refunded";

    // The orders list with its filters and the open order in the address. "date" is always written, even empty (every day), so
    // that an address without it can mean "today".
    public static string AdminOrders(DateOnly? date, string? status, string? search, int? order, string? pay = null)
    {
        var parts = new List<string> { "date=" + (date is { } d ? d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) : "") };
        if (!string.IsNullOrEmpty(status)) { parts.Add("status=" + Uri.EscapeDataString(status)); }
        if (!string.IsNullOrEmpty(search)) { parts.Add("q=" + Uri.EscapeDataString(search)); }
        if (!string.IsNullOrEmpty(pay)) { parts.Add("pay=" + Uri.EscapeDataString(pay)); }
        if (order is { } o) { parts.Add("order=" + o.ToString(System.Globalization.CultureInfo.InvariantCulture)); }
        return AdminOrdersPath + "?" + string.Join("&", parts);
    }

    // F58: the items and their stock, and the form of one item.
    public const string AdminItemsPath = "/admin/items";

    public static string AdminItemSavePath(int id) => $"{AdminItemsPath}/{id}/save";

    // Items from and to a CSV (wave 4a).
    public const string AdminItemsExportPath = "/admin/items/export.csv";

    public const string AdminItemsImportPath = "/admin/items/import";

    public const string AdminItemsImportApplyPath = "/admin/items/import/apply";

    // The items list with its filters and the open item in the address.
    public static string AdminItems(string? search, string? status, string? category, int? item)
    {
        var parts = new List<string>();
        if (!string.IsNullOrEmpty(search)) { parts.Add("q=" + Uri.EscapeDataString(search)); }
        if (!string.IsNullOrEmpty(status)) { parts.Add("status=" + Uri.EscapeDataString(status)); }
        if (!string.IsNullOrEmpty(category)) { parts.Add("category=" + Uri.EscapeDataString(category)); }
        if (item is { } i) { parts.Add("item=" + i.ToString(System.Globalization.CultureInfo.InvariantCulture)); }
        return parts.Count == 0 ? AdminItemsPath : AdminItemsPath + "?" + string.Join("&", parts);
    }

    // F59: the discount codes. /admin/coupons/0/save makes a new one.
    public const string AdminCouponsPath = "/admin/coupons";

    public static string AdminCouponSavePath(int id) => $"{AdminCouponsPath}/{id}/save";

    // F59: the people who can sign in. /admin/users/0/save makes a new one.
    public const string AdminUsersPath = "/admin/users";

    public static string AdminUserSavePath(int id) => $"{AdminUsersPath}/{id}/save";

    public static string AdminUserPasswordPath(int id) => $"{AdminUsersPath}/{id}/password";

    // F59: the shop's settings (Owner only).
    public const string AdminSettingsPath = "/admin/settings";

    // The delivery sheet of one day (date=yyyy-MM-dd; none means today), to print.
    public const string AdminDeliveryPath = "/admin/delivery";

    public static string AdminDelivery(DateOnly day) => AdminDeliveryPath + "?date=" + day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    // The audit log (Owner only). The filter is "kind", not "action": "action" is a route value of MVC and would take its place.
    public const string AdminAuditPath = "/admin/audit";

    public static string AdminAudit(string? action, string? user, int page)
    {
        var parts = new List<string>();
        if (!string.IsNullOrEmpty(action)) { parts.Add("kind=" + Uri.EscapeDataString(action)); }
        if (!string.IsNullOrEmpty(user)) { parts.Add("user=" + Uri.EscapeDataString(user)); }
        if (page > 1) { parts.Add("page=" + page.ToString(System.Globalization.CultureInfo.InvariantCulture)); }
        return parts.Count == 0 ? AdminAuditPath : AdminAuditPath + "?" + string.Join("&", parts);
    }

    // The delivery limits: the general rule and the days with their own rule (wave 4a).
    public const string AdminCutoffsPath = "/admin/cutoffs";

    // The season campaigns (wave 4a). /admin/campaigns/0/save makes a new one.
    public const string AdminCampaignsPath = "/admin/campaigns";

    public static string AdminCampaignSavePath(int id) => $"{AdminCampaignsPath}/{id}/save";

    public static string AdminCampaignDeletePath(int id) => $"{AdminCampaignsPath}/{id}/delete";

    // The reviews (F30, wave 4b): tabs by status (`status=pending|approved|hidden`) and a decision on each.
    public const string AdminReviewsPath = "/admin/reviews";

    public static string AdminReviewDecidePath(int id) => $"{AdminReviewsPath}/{id}/decide";

    // The stats (wave 4c): `range` is 7, 30 or 90 days.
    public const string AdminStatsPath = "/admin/stats";

    public const string AdminLoginPath = "/admin/login";

    // The second step of the sign-in (wave 4c), and the Owner's setup of the 2-step code.
    public const string AdminLoginCodePath = "/admin/login/code";

    public const string AdminTwoStepPath = "/admin/account/2fa";

    public const string AdminTwoStepEnablePath = "/admin/account/2fa/enable";

    public const string AdminTwoStepDisablePath = "/admin/account/2fa/disable";

    public static string AdminUserTwoStepOffPath(int id) => $"{AdminUsersPath}/{id}/2fa-off";

    public const string AdminLogoutPath = "/admin/logout";

    public const string AdminAccountPath = "/admin/account";

    public const string AdminPasswordPath = "/admin/account/password";

    public const string AdminSignOutEverywherePath = "/admin/account/sign-out-everywhere";

    // Signed in, but the role is not enough for the screen.
    public const string AdminAccessDeniedPath = "/admin/denied";

    public static readonly IReadOnlyList<SiteLink> Header = [Home, Builder, Occasions, About, Blog, Track];
    public static readonly IReadOnlyList<SiteLink> FooterExplore = [Builder, About, Blog, Track];
    public static readonly IReadOnlyList<SiteLink> FooterLegal = [Terms, Privacy];
}
