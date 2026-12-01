using Microsoft.EntityFrameworkCore;
using Peekbox.Web.Data;

namespace Peekbox.Web.Services;

// What the items screen asks for (F58). Status: "" (all), "low" (stock 1 to LowStock), "out" (stock 0) or "expired" (the expiry
// date has passed). Category: a category id, or "" for all.
public sealed record AdminItemFilter(string? Search, string? Status, string? Category);

public sealed record AdminItemRow(int Id, string Name, string Brand, string CategoryName, long PriceVnd, int Stock, DateOnly? ExpiryDate);

// Capped is true when more items matched than are shown.
public sealed record AdminItemList(IReadOnlyList<AdminItemRow> Rows, bool Capped);

// The open item: what the edit form starts with. The slug and the picture are shown, not edited.
public sealed record AdminItemEdit(
    int Id, string Slug, string CategoryName, string ImagePath, string Name, string Brand, string Origin, int WeightGrams,
    long PriceVnd, int Stock, DateOnly? ExpiryDate, string Description);

// The text boxes of the edit form, as typed. StockWas is the stock the form was opened with.
public sealed record AdminItemForm(
    string? Name, string? Brand, string? Origin, string? Weight, string? Price, string? Stock, string? StockWas, string? Expiry,
    string? Description);

public enum ItemSave
{
    Saved,
    NotFound,
    Invalid,   // a box is empty or not a number or too big; Problems says which
    Stale,     // the stock changed (an order, or another person) since the form was opened, so nothing was saved
}

// Summary is the line for the audit log: what changed, old to new ("" when nothing changed).
public sealed record ItemSaveResult(ItemSave Outcome, IReadOnlyList<string> Problems, string Summary = "")
{
    public static ItemSaveResult Of(ItemSave outcome, string summary = "") => new(outcome, [], summary);
}

// The items of the admin (F58): the list with its filters and the edit of one item. Staff may change the stock only; Manager and
// Owner may change everything except the slug, the category and the picture (decision 2026-12-01: no create, no delete).
// The stock is written only if it is still what the form was opened with: an order placed meanwhile took some, and a number
// typed from an old page must not give it back.
public sealed class AdminItems(PeekboxDbContext db, BuilderLimits limits)
{
    public const int ListLimit = 300;

    public const int SearchMaxLength = 60;

    // From 1 up to this many left is "low" (the owner's number is not known yet; 5 is a placeholder, decision 2026-12-01).
    public const int LowStock = 5;

    public const int MaxStock = 100_000;

    public const long MaxPriceVnd = 100_000_000;

    public const int MaxWeightGrams = 50_000;

    public static string? Clean(string? text)
    {
        var trimmed = text?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        return trimmed.Length > SearchMaxLength ? trimmed[..SearchMaxLength] : trimmed;
    }

    public static string? StatusKey(string? status)
    {
        var key = status?.Trim().ToLowerInvariant();
        return key is "low" or "out" or "expired" ? key : null;
    }

    public async Task<IReadOnlyList<Category>> CategoriesAsync(CancellationToken cancellationToken = default) =>
        await db.Categories.AsNoTracking().OrderBy(c => c.SortOrder).ToListAsync(cancellationToken);

    public async Task<AdminItemList> ListAsync(AdminItemFilter filter, CancellationToken cancellationToken = default)
    {
        var items = db.Products.AsNoTracking();
        if (Clean(filter.Category) is { } category)
        {
            items = items.Where(p => p.CategoryId == category);
        }

        switch (StatusKey(filter.Status))
        {
            case "low":
                items = items.Where(p => p.Stock > 0 && p.Stock <= LowStock);
                break;
            case "out":
                items = items.Where(p => p.Stock == 0);
                break;
            case "expired":
                var today = limits.Today;
                items = items.Where(p => p.ExpiryDate != null && p.ExpiryDate < today);
                break;
        }

        if (Clean(filter.Search) is { } text)
        {
            // Name, brand or origin; case ignored, % and _ are plain characters.
            var pattern = "%" + text.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            items = items.Where(p => EF.Functions.ILike(p.Name, pattern) || EF.Functions.ILike(p.Brand, pattern) || EF.Functions.ILike(p.Origin, pattern));
        }

        var rows = await items
            .OrderBy(p => p.Stock == 0 ? 0 : p.Stock <= LowStock ? 1 : 2)
            .ThenBy(p => p.Name)
            .Take(ListLimit + 1)
            .Select(p => new AdminItemRow(p.Id, p.Name, p.Brand, p.Category!.Name, p.PriceVnd, p.Stock, p.ExpiryDate))
            .ToListAsync(cancellationToken);
        return new AdminItemList(rows.Take(ListLimit).ToList(), rows.Count > ListLimit);
    }

    public Task<AdminItemEdit?> FindAsync(int id, CancellationToken cancellationToken = default) =>
        db.Products.AsNoTracking().Where(p => p.Id == id)
            .Select(p => new AdminItemEdit(p.Id, p.Slug, p.Category!.Name, p.ImagePath, p.Name, p.Brand, p.Origin, p.WeightGrams, p.PriceVnd, p.Stock, p.ExpiryDate, p.Description))
            .SingleOrDefaultAsync(cancellationToken);

    // How many items need a look: sold out, low, past their date. The "needs attention" strip uses it.
    public async Task<(int SoldOut, int Low, int Expired)> CountsAsync(CancellationToken cancellationToken = default)
    {
        var today = limits.Today;
        var soldOut = await db.Products.CountAsync(p => p.Stock == 0, cancellationToken);
        var low = await db.Products.CountAsync(p => p.Stock > 0 && p.Stock <= LowStock, cancellationToken);
        var expired = await db.Products.CountAsync(p => p.ExpiryDate != null && p.ExpiryDate < today, cancellationToken);
        return (soldOut, low, expired);
    }

    // canEditAll is false for Staff: only the stock is read from the form, the other boxes are ignored.
    public async Task<ItemSaveResult> SaveAsync(int id, AdminItemForm form, bool canEditAll, CancellationToken cancellationToken = default)
    {
        var problems = new List<string>();

        var stock = AdminInput.Number(form.Stock, 0, MaxStock);
        if (stock is null)
        {
            problems.Add($"Tồn kho là số nguyên từ 0 đến {AdminInput.Thousands(MaxStock)}.");
        }

        // Without a valid "was", the stock is not touched: a hand-made request cannot overwrite it blindly.
        var stockWas = AdminInput.Number(form.StockWas, 0, int.MaxValue);
        if (stockWas is null)
        {
            problems.Add("Trang đã cũ, hãy mở lại món rồi lưu.");
        }

        string name = "", brand = "", origin = "", description = "";
        long price = 0;
        int weight = 0;
        DateOnly? expiry = null;
        if (canEditAll)
        {
            name = AdminInput.Required(form.Name, 200, "Tên món", problems);
            brand = AdminInput.Required(form.Brand, 100, "Thương hiệu", problems);
            origin = AdminInput.Required(form.Origin, 100, "Xuất xứ", problems);
            description = AdminInput.Required(form.Description, 1000, "Mô tả", problems);
            if (AdminInput.Number(form.Price, 1, MaxPriceVnd) is { } p)
            {
                price = p;
            }
            else
            {
                problems.Add($"Giá là số nguyên từ 1 đến {AdminInput.Thousands(MaxPriceVnd)} đồng.");
            }

            if (AdminInput.Number(form.Weight, 1, MaxWeightGrams) is { } w)
            {
                weight = (int)w;
            }
            else
            {
                problems.Add($"Khối lượng là số nguyên gam từ 1 đến {AdminInput.Thousands(MaxWeightGrams)}.");
            }

            expiry = AdminInput.Date(form.Expiry, "Hạn dùng", problems);
        }

        if (problems.Count > 0)
        {
            return new ItemSaveResult(ItemSave.Invalid, problems);
        }

        var before = await FindAsync(id, cancellationToken);
        var newStock = (int)stock!.Value;
        var was = (int)stockWas!.Value;
        var changeStock = newStock != was;

        // One statement. The stock is part of it only when it was edited, and then only if it still equals what the form was
        // opened with; so an order placed meanwhile makes the whole save stale instead of being overwritten.
        var query = db.Products.Where(p => p.Id == id);
        if (changeStock)
        {
            query = query.Where(p => p.Stock == was);
        }

        int rows;
        if (canEditAll)
        {
            rows = changeStock
                ? await query.ExecuteUpdateAsync(s => s
                    .SetProperty(p => p.Name, name).SetProperty(p => p.Brand, brand).SetProperty(p => p.Origin, origin)
                    .SetProperty(p => p.Description, description).SetProperty(p => p.PriceVnd, price).SetProperty(p => p.WeightGrams, weight)
                    .SetProperty(p => p.ExpiryDate, expiry).SetProperty(p => p.Stock, newStock), cancellationToken)
                : await query.ExecuteUpdateAsync(s => s
                    .SetProperty(p => p.Name, name).SetProperty(p => p.Brand, brand).SetProperty(p => p.Origin, origin)
                    .SetProperty(p => p.Description, description).SetProperty(p => p.PriceVnd, price).SetProperty(p => p.WeightGrams, weight)
                    .SetProperty(p => p.ExpiryDate, expiry), cancellationToken);
        }
        else
        {
            if (!changeStock)
            {
                return await ExistsAsync(id, cancellationToken) ? ItemSaveResult.Of(ItemSave.Saved) : ItemSaveResult.Of(ItemSave.NotFound);
            }

            rows = await query.ExecuteUpdateAsync(s => s.SetProperty(p => p.Stock, newStock), cancellationToken);
        }

        if (rows == 1)
        {
            return ItemSaveResult.Of(ItemSave.Saved, Describe(before, canEditAll, name, brand, origin, weight, price, newStock, expiry, description));
        }

        return await ExistsAsync(id, cancellationToken) ? ItemSaveResult.Of(ItemSave.Stale) : ItemSaveResult.Of(ItemSave.NotFound);
    }

    // "Kẹo dừa: giá 55.000đ → 60.000đ; tồn kho 5 → 8" (the audit line); "" when nothing changed.
    private static string Describe(AdminItemEdit? before, bool all, string name, string brand, string origin, int weight, long price, int stock, DateOnly? expiry, string description)
    {
        if (before is null)
        {
            return "";
        }

        var changes = new List<string>();
        if (stock != before.Stock) { changes.Add($"tồn kho {before.Stock} → {stock}"); }
        if (all)
        {
            if (price != before.PriceVnd) { changes.Add($"giá {Formatting.Vnd.Format(before.PriceVnd)} → {Formatting.Vnd.Format(price)}"); }
            if (expiry != before.ExpiryDate) { changes.Add($"hạn dùng {Formatting.VnDate.Expiry(before.ExpiryDate)} → {Formatting.VnDate.Expiry(expiry)}"); }
            if (weight != before.WeightGrams) { changes.Add($"khối lượng {before.WeightGrams} g → {weight} g"); }
            if (name != before.Name) { changes.Add($"tên → {name}"); }
            if (brand != before.Brand) { changes.Add("thương hiệu"); }
            if (origin != before.Origin) { changes.Add("xuất xứ"); }
            if (description != before.Description) { changes.Add("mô tả"); }
        }

        return changes.Count == 0 ? "" : $"{before.Name}: {string.Join("; ", changes)}";
    }

    private Task<bool> ExistsAsync(int id, CancellationToken cancellationToken) => db.Products.AnyAsync(p => p.Id == id, cancellationToken);
}
