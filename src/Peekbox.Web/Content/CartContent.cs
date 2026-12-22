using System.Text.Json;

namespace Peekbox.Web.Content;

// Every sentence of the cart page (content/data/cart.json, read once at start; the project copies it next to the app as
// Content/cart.json). One copy is shared by every request, so it is read-only. A missing key stops the app, with a message
// that names the file.
public sealed record CartContent(
    string Title,
    string BoxTitle,
    string Edit,
    string Clear,
    string Delivery,
    string NoDate,
    string Budget,
    string ItemFacts,
    string Quantity,
    string Change,
    string ChangeLabel,
    string Free,
    string SlipTitle,
    string Count,
    string CouponLine,
    string WardLabel,
    string WardNone,
    string WardButton,
    string Fee,
    string FeeLater,
    string CouponOpen,
    string CouponLabel,
    string CouponPlaceholder,
    string CouponApply,
    string CouponRemove,
    string CouponRemoveLabel,
    string CouponTooMany,
    string Subtotal,
    string Total,
    string TaxNote,
    string Checkout,
    string ReasonLate,
    string ReasonCoupon,
    string ReasonNoDate,
    string ReasonDatePast,
    string EmptyTitle,
    string EmptyText,
    string EmptyTextEnd,
    string EmptyButton,
    string EmptyLink)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        RespectNullableAnnotations = true,
        // Without this a key missing from the file is not an error: the text just becomes null.
        RespectRequiredConstructorParameters = true,
    };

    public static string FilePath => Path.Combine(AppContext.BaseDirectory, "Content", "cart.json");

    public static CartContent Load(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<CartContent>(File.ReadAllText(path), JsonOptions)
                ?? throw new InvalidOperationException("the file is empty.");
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            throw new InvalidOperationException($"{path}: {e.Message}", e);
        }
    }
}
