using System.Globalization;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Peekbox.Web.Models.Admin;
using Peekbox.Web.Navigation;
using Peekbox.Web.Security.Admin;
using Peekbox.Web.Services;

namespace Peekbox.Web.Controllers.Admin;

// Items from and to a CSV (wave 4a). Manager and Owner. The import only updates existing items (price, stock, expiry) and is two steps:
// read and show everything (nothing written), then a button writes all of it or none (see AdminItemsCsv).
[Authorize(Policy = AdminPolicies.ManagerUp)]
public class AdminItemsCsvController(AdminItemsCsv csv, BuilderLimits limits) : AdminControllerBase
{
    private const string ItemsNoticeKey = "adminItemsNotice";
    private const string ItemsErrorKey = "adminItemsError";

    private int UserId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;

    [HttpGet(SiteLinks.AdminItemsExportPath)]
    public async Task<IActionResult> Export(CancellationToken cancellationToken)
    {
        var text = await csv.ExportAsync(cancellationToken);
        await AuditAsync(AuditActions.CsvExport, "items", $"{text.Count(c => c == '\n') - 1} món");
        return File(Encoding.UTF8.GetBytes(text), "text/csv; charset=utf-8", $"mon-hang-{limits.Today.ToString(BuilderLimits.DateFormat, CultureInfo.InvariantCulture)}.csv");
    }

    [HttpGet(SiteLinks.AdminItemsImportPath)]
    [HttpHead(SiteLinks.AdminItemsImportPath)]
    public IActionResult Index() => View(new AdminItemsImportViewModel(null, null));

    [HttpPost(SiteLinks.AdminItemsImportPath)]
    [RequestSizeLimit(ItemCsv.MaxBytes * 2)]
    [RequestFormLimits(MultipartBodyLengthLimit = ItemCsv.MaxBytes * 2)]
    public async Task<IActionResult> Preview(IFormFile? file, CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
        {
            return View("Index", new AdminItemsImportViewModel(null, "Chọn một tệp CSV."));
        }

        if (file.Length > ItemCsv.MaxBytes)
        {
            return View("Index", new AdminItemsImportViewModel(null, $"Tệp lớn quá {ItemCsv.MaxBytes / 1000} KB."));
        }

        string text;
        try
        {
            await using var stream = file.OpenReadStream();
            using var reader = new StreamReader(stream, new UTF8Encoding(false, throwOnInvalidBytes: true), detectEncodingFromByteOrderMarks: true);
            text = await reader.ReadToEndAsync(cancellationToken);
        }
        catch (DecoderFallbackException)
        {
            return View("Index", new AdminItemsImportViewModel(null, "Tệp không phải UTF-8. Hãy lưu lại bằng UTF-8 (trong Excel: CSV UTF-8)."));
        }

        return View("Index", new AdminItemsImportViewModel(await csv.PreviewAsync(text, UserId, cancellationToken), null));
    }

    [HttpPost(SiteLinks.AdminItemsImportApplyPath)]
    public async Task<IActionResult> Apply(string? payload, CancellationToken cancellationToken)
    {
        var result = await csv.ApplyAsync(payload, UserId, cancellationToken);
        switch (result.Outcome)
        {
            case ItemCsvApply.Applied:
                await AuditAsync(AuditActions.CsvImport, "items", $"{result.Rows} món được cập nhật");
                TempData[ItemsNoticeKey] = $"Đã nhập CSV: cập nhật {result.Rows} món.";
                return LocalRedirect(SiteLinks.AdminItemsPath);
            case ItemCsvApply.Stale:
                TempData[ItemsErrorKey] = $"Tồn kho của \"{result.Detail}\" vừa thay đổi (có đơn mới hoặc người khác vừa sửa), nên chưa nhập gì. Hãy xuất lại tệp, sửa rồi nhập lại.";
                return LocalRedirect(SiteLinks.AdminItemsPath);
            case ItemCsvApply.NotFound:
                TempData[ItemsErrorKey] = $"Món \"{result.Detail}\" không còn nữa, nên chưa nhập gì.";
                return LocalRedirect(SiteLinks.AdminItemsPath);
            case ItemCsvApply.Nothing:
                TempData[ItemsNoticeKey] = "Không có gì thay đổi.";
                return LocalRedirect(SiteLinks.AdminItemsPath);
            default:
                return View("Index", new AdminItemsImportViewModel(null, "Bản xem trước đã hết hạn hoặc không dùng được. Hãy chọn tệp và xem lại."));
        }
    }
}
