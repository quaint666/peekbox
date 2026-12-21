using System.Text.Json;

namespace Peekbox.Web.Content;

// The text of the item page (/items/{slug}) that is not in the database or in ItemDetails (content/data/item.json, read once at
// start; the project copies it next to the app as Content/item.json). One copy is shared by every request, so it is read-only.
// A missing key stops the app, with a message that names the file. {0} and {1} are filled by the page with what the server worked out.
public sealed record ItemContent(
    string TaxNote,
    string RatingNone,
    string RatingLabel,
    string RatingCount,
    string FactExpiry,
    string FactWeight,
    string FactOrigin,
    string FactBrand,
    string FactAllergens,
    string ShareLabel,
    string ShareCopy,
    string ShareSystem,
    string BuyRegion,
    string BuyStart,
    string BuyStartNote,
    string BuyBox,
    string BuyInDate,
    string BuyAdd,
    string BuyLate,
    string BuyLateMargin,
    string BuyChangeDate,
    string SoldOut,
    string DescriptionTitle,
    string SafetyTitle,
    string SafetyIngredients,
    string SafetyAllergens,
    string SafetyStorage,
    string SafetyUpdated,
    string SafetyNote,
    string DeliveryTitle,
    string DeliveryShipping,
    string DeliveryShippingText,
    string DeliveryFee,
    string DeliveryFeeText,
    string DeliveryFeeLink,
    string DeliveryFeeEnd,
    string DeliveryExpiry,
    string DeliveryExpiryText,
    string DeliveryReturns,
    string DeliveryReturnsText,
    string DeliveryReturnsLink,
    string ReviewsTitle,
    string ReviewsEmpty,
    string ReviewsWrite,
    string TogetherTitle,
    string RecentTitle)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        RespectNullableAnnotations = true,
        // Without this a key missing from the file is not an error: the text just becomes null.
        RespectRequiredConstructorParameters = true,
    };

    public static string FilePath => Path.Combine(AppContext.BaseDirectory, "Content", "item.json");

    public static ItemContent Load(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<ItemContent>(File.ReadAllText(path), JsonOptions)
                ?? throw new InvalidOperationException("the file is empty.");
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            throw new InvalidOperationException($"{path}: {e.Message}", e);
        }
    }
}
