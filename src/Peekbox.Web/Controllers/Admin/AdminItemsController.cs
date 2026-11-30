using Microsoft.AspNetCore.Mvc;
using Peekbox.Web.Models.Admin;
using Peekbox.Web.Navigation;
using Peekbox.Web.Security.Admin;
using Peekbox.Web.Services;

namespace Peekbox.Web.Controllers.Admin;

// The items of the admin (F58; mockups 03 and state 16). Any staff member opens the list; Staff may change the stock, Manager and
// Owner everything the form shows. No create and no delete (decision 2026-12-01). Filters are in the address (GET) so a page
// can be bookmarked; the form of one item is a POST that comes back to the same list.
public class AdminItemsController(AdminItems items, BuilderLimits limits) : AdminControllerBase
{
    private const string NoticeKey = "adminItemsNotice";
    private const string ErrorKey = "adminItemsError";

    private bool CanEditAll => User.IsInRole(AdminRoles.Owner) || User.IsInRole(AdminRoles.Manager);

    [HttpGet(SiteLinks.AdminItemsPath)]
    [HttpHead(SiteLinks.AdminItemsPath)]
    public async Task<IActionResult> Index(string? q, string? status, string? category, int? item, CancellationToken cancellationToken)
    {
        var filter = new AdminItemFilter(AdminItems.Clean(q), AdminItems.StatusKey(status), AdminItems.Clean(category));
        return await ShowAsync(filter, item, null, [], TempData[NoticeKey] as string, TempData[ErrorKey] as string, cancellationToken);
    }

    [HttpPost("/admin/items/{id:int}/save")]
    public async Task<IActionResult> Save(
        int id, string? name, string? brand, string? origin, string? weight, string? price, string? stock, string? stockWas, string? expiry,
        string? description, string? filterQ, string? filterStatus, string? filterCategory, CancellationToken cancellationToken)
    {
        var filter = new AdminItemFilter(AdminItems.Clean(filterQ), AdminItems.StatusKey(filterStatus), AdminItems.Clean(filterCategory));
        var form = new AdminItemForm(name, brand, origin, weight, price, stock, stockWas, expiry, description);
        var result = await items.SaveAsync(id, form, CanEditAll, cancellationToken);
        switch (result.Outcome)
        {
            case ItemSave.Saved:
                if (result.Summary.Length > 0)
                {
                    await AuditAsync(AuditActions.ItemSave, $"item:{id}", result.Summary);
                }

                TempData[NoticeKey] = "Đã lưu món hàng.";
                return LocalRedirect(SiteLinks.AdminItems(filter.Search, filter.Status, filter.Category, id));
            case ItemSave.NotFound:
                TempData[ErrorKey] = "Không tìm thấy món hàng này.";
                return LocalRedirect(SiteLinks.AdminItems(filter.Search, filter.Status, filter.Category, null));
            case ItemSave.Stale:
                TempData[ErrorKey] = "Tồn kho vừa thay đổi (có đơn mới hoặc người khác vừa sửa), nên chưa lưu gì. Trang đã tải lại: kiểm tra rồi lưu lại.";
                return LocalRedirect(SiteLinks.AdminItems(filter.Search, filter.Status, filter.Category, id));
            default:
                return await ShowAsync(filter, id, form, result.Problems, null, null, cancellationToken);
        }
    }

    private async Task<IActionResult> ShowAsync(
        AdminItemFilter filter, int? open, AdminItemForm? typed, IReadOnlyList<string> problems, string? notice, string? error,
        CancellationToken cancellationToken)
    {
        var list = await items.ListAsync(filter, cancellationToken);
        var selectedId = open ?? list.Rows.FirstOrDefault()?.Id;
        var selected = selectedId is { } id ? await items.FindAsync(id, cancellationToken) : null;
        var categories = await items.CategoriesAsync(cancellationToken);
        var model = new AdminItemsViewModel(filter, list, selected, categories, CanEditAll, limits.Today, notice, problems, typed, error);
        return View("Index", model);
    }
}
