using Peekbox.Web.Data;
using Peekbox.Web.Navigation;
using Peekbox.Web.Services;

namespace Peekbox.Web.Models.Admin;

// The items screen (F58). Selected is the open item (the one in the address, else the first of the list); it may be an item
// that the filters do not show. Typed is what the edit form shows when the last save was refused (the boxes as typed, so
// nothing has to be typed again); null shows the stored values.
public sealed record AdminItemsViewModel(
    AdminItemFilter Filter, AdminItemList List, AdminItemEdit? Selected, IReadOnlyList<Category> Categories, bool CanEditAll,
    DateOnly Today, string? Notice, IReadOnlyList<string> Problems, AdminItemForm? Typed = null, string? Error = null)
{
    public string Search => Filter.Search ?? "";

    public string StatusKey => AdminItems.StatusKey(Filter.Status) ?? "";

    public string CategoryKey => Filter.Category ?? "";

    public bool Narrowed => AdminItems.Clean(Filter.Search) is not null || StatusKey.Length > 0 || AdminItems.Clean(Filter.Category) is not null;

    public string Link(int? item) => SiteLinks.AdminItems(Search, StatusKey, CategoryKey, item);

    public string Value(Func<AdminItemForm, string?> typed, string stored) => Typed is { } form ? typed(form) ?? "" : stored;
}
