using System.Globalization;
using System.Text.Json;

namespace Peekbox.Web.Content;

// The text of the occasion pages that is not in the database (content/data/occasions.json, read once at start; the project
// copies it next to the app as Content/occasions.json). One copy is shared by every request, so it is read-only. A missing key
// or a short lead for a name that is not an occasion stops the app, with a message that names the file.
public sealed record OccasionsContent(
    string BudgetTitle,
    string All,
    string Total,
    string Close,
    string DialogLabel,
    string Count,
    string Start,
    string Quantity,
    string BloomyTitle,
    string BloomyText,
    IReadOnlyDictionary<string, string> Leads)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        RespectNullableAnnotations = true,
        // Without this a key missing from the file is not an error: the text just becomes null.
        RespectRequiredConstructorParameters = true,
    };

    public static string FilePath => Path.Combine(AppContext.BaseDirectory, "Content", "occasions.json");

    public static OccasionsContent Load(string path)
    {
        try
        {
            var content = JsonSerializer.Deserialize<OccasionsContent>(File.ReadAllText(path), JsonOptions)
                ?? throw new InvalidOperationException("the file is empty.");
            foreach (var id in content.Leads.Keys.Where(id => !OccasionDatesContent.OccasionIds.Contains(id)))
            {
                throw new InvalidOperationException($"the lead \"{id}\" is not an occasion.");
            }

            return content;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            throw new InvalidOperationException($"{path}: {e.Message}", e);
        }
    }

    // The line under the title: the occasion's short text (if it has one) and how many hampers it has, in all budgets.
    public string Lead(string occasionId, int hamperCount)
    {
        var count = string.Format(CultureInfo.InvariantCulture, Count, hamperCount);
        return Leads.TryGetValue(occasionId, out var lead) ? lead + " " + count : count;
    }
}
