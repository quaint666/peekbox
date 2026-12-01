using Peekbox.Web.Services;

namespace Peekbox.Web.Models.Admin;

// The import page: Preview is the result of reading a file (null before any); Error is a refusal before reading.
public sealed record AdminItemsImportViewModel(ItemCsvPreview? Preview, string? Error);
