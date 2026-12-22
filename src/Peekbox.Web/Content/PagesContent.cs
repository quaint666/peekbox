using System.Text.Json;

namespace Peekbox.Web.Content;

// The labels of the content pages (About, the blog, the legal page's frame, the error pages) that are not in their Markdown
// files (content/data/pages.json, read once at start; the project copies it next to the app as Content/pages.json).
// Read-only, shared by every request: the error pages need nothing else, so they show when the database is down. A missing
// key stops the app.
public sealed record PagesContent(
    string ContactTitle,
    string ContactZalo,
    string ContactPhone,
    string ContactEmail,
    string ContactAddress,
    string ContactHours,
    string BlogLead,
    string BlogMinutes,
    string BlogMore,
    string PostCtaTitle,
    string PostCtaText,
    string PostCtaButton,
    string LegalTitle,
    string LegalContents,
    string ErrorHome,
    string ErrorBuild,
    string ErrorOccasions,
    string NotFoundTitle,
    string NotFoundText,
    string BadRequestTitle,
    string BadRequestText,
    string TooManyTitle,
    string TooManyText,
    string ServerTitle,
    string ServerText,
    string Incident,
    string IncidentHint)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        RespectNullableAnnotations = true,
        // Without this a key missing from the file is not an error: the text just becomes null.
        RespectRequiredConstructorParameters = true,
    };

    public static string FilePath => Path.Combine(AppContext.BaseDirectory, "Content", "pages.json");

    public static PagesContent Load(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<PagesContent>(File.ReadAllText(path), JsonOptions)
                ?? throw new InvalidOperationException("the file is empty.");
        }
        catch (Exception e) when (e is IOException or JsonException or InvalidOperationException)
        {
            throw new InvalidOperationException($"Cannot read {path}: {e.Message}", e);
        }
    }
}
