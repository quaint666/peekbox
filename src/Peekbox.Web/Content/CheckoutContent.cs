using System.Text.Json;

namespace Peekbox.Web.Content;

// The sentences of the checkout page (content/data/checkout.json, read once at start; the project copies it next to the app as
// Content/checkout.json). One copy is shared by every request, so it is read-only. A missing key stops the app, with a message
// that names the file.
public sealed record CheckoutContent(
    string Title,
    string TooManyTitle,
    string TooManyText,
    string ErrorsTitle,
    string Sender,
    string Name,
    string Phone,
    string Email,
    string Optional,
    string EmailHint,
    string InvoiceAsk,
    string InvoiceCompany,
    string InvoiceTax,
    string InvoiceTaxPlaceholder,
    string InvoiceAddress,
    string InvoiceNote,
    string Recipient,
    string RecipientName,
    string RecipientPhone,
    string Ward,
    string WardNone,
    string FeeAny,
    string FeeWard,
    string Street,
    string StreetPlaceholder,
    string Date,
    string DateChange,
    string DateNote,
    string Window,
    string WindowFull,
    string DayFull,
    string DayFullNearest,
    string DayFullChange,
    string Card,
    string CardMessage,
    string CardPlaceholder,
    string HidePrices,
    string HidePricesNote,
    string Payment,
    string Zalopay,
    string ZalopayNote,
    string Cod,
    string CodNote,
    string SubmitZalopay,
    string SubmitCod,
    string SlipTitle,
    string SlipEdit,
    string SlipEditLabel,
    string SlipBox,
    string SlipDelivery,
    string CouponLine,
    string Free,
    string Fee,
    string FeeLater,
    string Subtotal,
    string Total,
    string TaxNote,
    string Agree,
    string And,
    string Sample,
    string SoTitleOne,
    string SoTitleMany,
    string SoGone,
    string SoFewer,
    string SoNotCharged,
    string SoBox,
    string SoFacts,
    string SoRemoved,
    string SoGoods,
    string SoLeftStart,
    string SoLeftEnd,
    string SoOver,
    string SoEmpty,
    string SoOffers,
    string SoWeight,
    string SoAdd,
    string SoAddLabel,
    string SoAll,
    string SoOrder)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        RespectNullableAnnotations = true,
        // Without this a key missing from the file is not an error: the text just becomes null.
        RespectRequiredConstructorParameters = true,
    };

    public static string FilePath => Path.Combine(AppContext.BaseDirectory, "Content", "checkout.json");

    public static CheckoutContent Load(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<CheckoutContent>(File.ReadAllText(path), JsonOptions)
                ?? throw new InvalidOperationException("the file is empty.");
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            throw new InvalidOperationException($"{path}: {e.Message}", e);
        }
    }
}
