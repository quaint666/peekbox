using System.Text.Json;

namespace Peekbox.Web.Content;

// The Vietnamese text of the home page. It lives in content/data/home.json (one
// copy); the project copies it next to the app as Content/home.json, and it is
// read once, when the app starts. One copy is shared by every request, so it is
// read-only (IReadOnlyList, a record). The season banner is not here: it comes from the occasion (Services/SeasonBanner.cs).
// A "{0}" in a text is filled with the occasion's name or a count.
public sealed record HomeContent(
    IReadOnlyList<string> TitleLines,
    string Lead,
    string PrimaryButton,
    string HampersLink,
    HomeFeatured Featured,
    string TotalLabel,
    string SeasonOccasion,
    string HampersTitle,
    string HampersText,
    string HampersAll,
    string PreviousLabel,
    string NextLabel,
    IReadOnlyList<string> CommitmentsTitleLines,
    IReadOnlyList<HomeCommitment> Commitments,
    string OccasionsTitle,
    string OccasionCount,
    string ReviewsTitle,
    IReadOnlyList<HomeOccasion> Occasions)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        RespectNullableAnnotations = true,
        // Without this a key missing from the file is not an error: the text just becomes null.
        RespectRequiredConstructorParameters = true,
    };

    public static string FilePath => Path.Combine(AppContext.BaseDirectory, "Content", "home.json");

    public static HomeContent Load(string path) =>
        Parse(File.ReadAllText(path)) ?? throw new InvalidOperationException($"{path} is empty.");

    // Throws JsonException if the JSON is broken or a key is missing.
    public static HomeContent? Parse(string json) => JsonSerializer.Deserialize<HomeContent>(json, JsonOptions);
}

// The hamper drawn open at the top of the page, and where each of its items sits on its photo.
public sealed record HomeFeatured(string Hamper, string ImageAlt, IReadOnlyList<HomeDot> Dots);

// Item is a product slug; X and Y are percent of the photo's width and height.
public sealed record HomeDot(string Item, int X, int Y);

// A commitment: its text and the picture beside it. PhoneImage is the picture a narrow screen shows. File names in wwwroot/images/home/.
public sealed record HomeCommitment(string Title, string Text, string Image, string PhoneImage, string Alt);

// An occasion card: Id is the occasion's key in content/data/hampers.json, and the card opens its page. The accent is a key (tet, valentine, women, midautumn, teachers, christmas), not a colour; the colours are in home.css and tokens.css.
// Chip is the date label, Image a file name in wwwroot/images/occasions/.
public sealed record HomeOccasion(string Id, string Name, string Accent, string Chip, string Image);
