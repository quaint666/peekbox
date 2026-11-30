using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Peekbox.Web.Data;

namespace Peekbox.Web.Services;

// One row the file would change. A null New... means "leave it as it is". OldStock is what the stock was when the file was read:
// applying changes the stock only if it is still that (an order may have taken some meanwhile).
public sealed record ItemCsvChange(
    string Slug, string Name, int OldStock, int? NewStock, long OldPrice, long? NewPrice, DateOnly? OldExpiry, bool SetExpiry, DateOnly? NewExpiry);

public sealed record ItemCsvPreview(IReadOnlyList<string> Problems, IReadOnlyList<ItemCsvChange> Changes, int Unchanged, string? Payload);

public enum ItemCsvApply { Applied, Expired, Stale, NotFound, Nothing }

public sealed record ItemCsvApplyResult(ItemCsvApply Outcome, int Rows = 0, string? Detail = null);

// What goes into the hidden box between the preview and the confirmation: the changes and who may apply them.
internal sealed record ItemCsvPayload(int UserId, List<ItemCsvChange> Changes);

// Items from and to a CSV (wave 4a; Manager and Owner): an export of slug, name, price, stock and expiry, and an import that only
// UPDATES existing items by slug (price, stock, expiry), in two steps. Step 1 reads the file and shows every change and every
// problem; nothing is written. Step 2 (a button on that page) writes all of it in one transaction or none of it. The changes travel
// in a protected, time-limited box tied to the person, so a changed or old page cannot write something that was not shown.
public sealed class AdminItemsCsv(PeekboxDbContext db, IDataProtectionProvider protection)
{
    public static readonly TimeSpan PreviewLifetime = TimeSpan.FromMinutes(30);

    private readonly Microsoft.AspNetCore.DataProtection.ITimeLimitedDataProtector protector =
        protection.CreateProtector("Peekbox.AdminItemsCsv.v1").ToTimeLimitedDataProtector();

    public async Task<string> ExportAsync(CancellationToken cancellationToken = default)
    {
        var items = await db.Products.AsNoTracking().OrderBy(p => p.Slug).Select(p => new { p.Slug, p.Name, p.PriceVnd, p.Stock, p.ExpiryDate }).ToListAsync(cancellationToken);
        var text = new StringBuilder('﻿'.ToString());
        text.Append(ItemCsv.Line(ItemCsv.Header));
        foreach (var item in items)
        {
            text.Append(ItemCsv.Line(
                ItemCsv.Cell(item.Slug), ItemCsv.Cell(item.Name), ItemCsv.Cell(item.PriceVnd.ToString(CultureInfo.InvariantCulture), text: false),
                ItemCsv.Cell(item.Stock.ToString(CultureInfo.InvariantCulture), text: false),
                ItemCsv.Cell(item.ExpiryDate?.ToString(BuilderLimits.DateFormat, CultureInfo.InvariantCulture), text: false)));
        }

        return text.ToString();
    }

    public async Task<ItemCsvPreview> PreviewAsync(string text, int userId, CancellationToken cancellationToken = default)
    {
        var (records, problem) = ItemCsv.Parse(text);
        if (problem is not null)
        {
            return Refused(problem);
        }

        if (records.Count == 0)
        {
            return Refused("Tệp trống.");
        }

        var header = records[0].Select(h => h.Trim().ToLowerInvariant()).ToList();
        int Col(string name) => header.IndexOf(name);
        var (slugCol, priceCol, stockCol, expiryCol) = (Col("slug"), Col("price"), Col("stock"), Col("expiry"));
        if (slugCol < 0 || (priceCol < 0 && stockCol < 0 && expiryCol < 0))
        {
            return Refused("Dòng đầu phải có cột slug và ít nhất một trong các cột price, stock, expiry. Hãy xuất tệp từ trang này để lấy mẫu.");
        }

        if (header.Count != header.Distinct().Count())
        {
            return Refused("Dòng đầu có cột bị lặp.");
        }

        if (records.Count - 1 > ItemCsv.MaxRows)
        {
            return Refused($"Tệp có quá {ItemCsv.MaxRows} dòng.");
        }

        var slugs = records.Skip(1).Select(r => Field(r, slugCol).Trim()).Where(s => s.Length > 0).Distinct().ToList();
        var items = await db.Products.AsNoTracking().Where(p => slugs.Contains(p.Slug)).ToDictionaryAsync(p => p.Slug, cancellationToken);

        var problems = new List<string>();
        var changes = new List<ItemCsvChange>();
        var seen = new HashSet<string>();
        var unchanged = 0;
        for (var n = 1; n < records.Count; n++)
        {
            var line = n + 1;
            var row = records[n];
            var slug = Field(row, slugCol).Trim();
            if (slug.Length == 0)
            {
                problems.Add($"Dòng {line}: thiếu slug.");
                continue;
            }

            if (!seen.Add(slug))
            {
                problems.Add($"Dòng {line}: slug {Show(slug)} bị lặp trong tệp.");
                continue;
            }

            if (!items.TryGetValue(slug, out var item))
            {
                problems.Add($"Dòng {line}: không có món nào với slug {Show(slug)} (tệp này chỉ cập nhật món có sẵn).");
                continue;
            }

            var (newPrice, newStock, setExpiry, newExpiry) = ((long?)null, (int?)null, false, (DateOnly?)null);
            var rowProblem = false;

            if (priceCol >= 0 && Field(row, priceCol).Trim() is { Length: > 0 } priceText)
            {
                if (AdminInput.Number(priceText, 1, AdminItems.MaxPriceVnd) is { } price)
                {
                    newPrice = price == item.PriceVnd ? null : price;
                }
                else
                {
                    problems.Add($"Dòng {line} ({Show(slug)}): giá phải là số nguyên từ 1 đến {AdminInput.Thousands(AdminItems.MaxPriceVnd)}.");
                    rowProblem = true;
                }
            }

            if (stockCol >= 0 && Field(row, stockCol).Trim() is { Length: > 0 } stockText)
            {
                if (AdminInput.Number(stockText, 0, AdminItems.MaxStock) is { } stock)
                {
                    newStock = stock == item.Stock ? null : (int)stock;
                }
                else
                {
                    problems.Add($"Dòng {line} ({Show(slug)}): tồn kho phải là số nguyên từ 0 đến {AdminInput.Thousands(AdminItems.MaxStock)}.");
                    rowProblem = true;
                }
            }

            if (expiryCol >= 0 && Field(row, expiryCol).Trim() is { Length: > 0 } expiryText)
            {
                if (expiryText == "-")
                {
                    setExpiry = item.ExpiryDate is not null;   // "-" clears the date
                }
                else if (DateOnly.TryParseExact(expiryText, BuilderLimits.DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                {
                    setExpiry = date != item.ExpiryDate;
                    newExpiry = date;
                }
                else
                {
                    problems.Add($"Dòng {line} ({Show(slug)}): hạn dùng phải có dạng năm-tháng-ngày (2027-05-30), hoặc dấu - để xóa.");
                    rowProblem = true;
                }
            }

            if (rowProblem)
            {
                continue;
            }

            if (newPrice is null && newStock is null && !setExpiry)
            {
                unchanged++;
                continue;
            }

            changes.Add(new ItemCsvChange(slug, item.Name, item.Stock, newStock, item.PriceVnd, newPrice, item.ExpiryDate, setExpiry, newExpiry));
        }

        if (problems.Count > 0)
        {
            return new ItemCsvPreview(problems.Take(50).Append(problems.Count > 50 ? $"… và {problems.Count - 50} lỗi khác." : "").Where(p => p.Length > 0).ToList(), [], unchanged, null);
        }

        var payload = changes.Count == 0 ? null : protector.Protect(JsonSerializer.Serialize(new ItemCsvPayload(userId, changes)), PreviewLifetime);
        return new ItemCsvPreview([], changes, unchanged, payload);
    }

    public async Task<ItemCsvApplyResult> ApplyAsync(string? payload, int userId, CancellationToken cancellationToken = default)
    {
        ItemCsvPayload? data;
        try
        {
            data = payload is null ? null : JsonSerializer.Deserialize<ItemCsvPayload>(protector.Unprotect(payload));
        }
        catch (Exception e) when (e is System.Security.Cryptography.CryptographicException or JsonException)
        {
            return new ItemCsvApplyResult(ItemCsvApply.Expired);
        }

        if (data is null || data.UserId != userId)
        {
            return new ItemCsvApplyResult(ItemCsvApply.Expired);
        }

        if (data.Changes.Count == 0)
        {
            return new ItemCsvApplyResult(ItemCsvApply.Nothing);
        }

        // The whole file or nothing. Rows go in slug order so two imports cannot wait on each other.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        foreach (var change in data.Changes.OrderBy(c => c.Slug, StringComparer.Ordinal))
        {
            var slug = change.Slug;
            if (change.NewStock is { } stock
                && await db.Products.Where(p => p.Slug == slug && p.Stock == change.OldStock).ExecuteUpdateAsync(s => s.SetProperty(p => p.Stock, stock), cancellationToken) == 0)
            {
                await transaction.RollbackAsync(cancellationToken);
                return new ItemCsvApplyResult(await db.Products.AnyAsync(p => p.Slug == slug, cancellationToken) ? ItemCsvApply.Stale : ItemCsvApply.NotFound, 0, change.Name);
            }

            if (change.NewPrice is { } price)
            {
                await db.Products.Where(p => p.Slug == slug).ExecuteUpdateAsync(s => s.SetProperty(p => p.PriceVnd, price), cancellationToken);
            }

            if (change.SetExpiry)
            {
                var expiry = change.NewExpiry;
                await db.Products.Where(p => p.Slug == slug).ExecuteUpdateAsync(s => s.SetProperty(p => p.ExpiryDate, expiry), cancellationToken);
            }
        }

        await transaction.CommitAsync(cancellationToken);
        return new ItemCsvApplyResult(ItemCsvApply.Applied, data.Changes.Count);
    }

    private static ItemCsvPreview Refused(string problem) => new([problem], [], 0, null);

    private static string Field(string[] row, int index) => index < row.Length ? row[index] : "";

    // A slug as shown in a message: short, and never longer than a line.
    private static string Show(string slug) => "\"" + (slug.Length > 60 ? slug[..60] + "…" : slug) + "\"";
}
