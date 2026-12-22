using System.Text.Json;

namespace Peekbox.Web.Content;

// The text of an order's page, the payment-failed page and the track page (content/data/orders.json, read once at start; the
// project copies it next to the app as Content/orders.json). The words for a status, a window and a payment are in the code,
// which the email uses too. One copy is shared by every request, so it is read-only. A missing key stops the app.
public sealed record OrdersContent(
    string Title,
    string ThanksTitle,
    string FailedTitle,
    string FailedLead,
    string CancelledTitle,
    string CancelledLeadStart,
    string CancelledLeadEnd,
    string CodeStart,
    string CodeMiddle,
    string CodeLink,
    string CodeEnd,
    string NoEmail,
    string Copy,
    string BigWhen,
    string BigTo,
    string StatusTitle,
    string StatusNew,
    string StatusPreparing,
    string Payment,
    string PayTitle,
    string PayText,
    string PayButton,
    string PayCheck,
    string PayFailed,
    string PayFailedLink,
    string NoticePaid,
    string NoticeNotYet,
    string NoticeUnavailable,
    string TooMany,
    string ItemsTitle,
    string ItemFacts,
    string Free,
    string DeliveryTitle,
    string Recipient,
    string Address,
    string Day,
    string Calendar,
    string Tracking,
    string CardMessage,
    string Wrapping,
    string HidePrices,
    string Invoice,
    string MoneyTitle,
    string Goods,
    string Packaging,
    string Coupon,
    string DeliveryFee,
    string Total,
    string SamplePrices,
    string NewBox,
    string Again,
    string AgainOff,
    string AgainShort,
    string AgainShortEnd,
    string ReplaceTitle,
    string ReplaceText,
    string ReplaceKeep,
    string ReplaceYes,
    string FailNoZalopay,
    string FailAgain,
    string FailLead,
    string FailRetry,
    string FailCash,
    string FailView,
    string TrackTitle,
    string TrackLead,
    string TrackWaitTitle,
    string TrackWaitText,
    string TrackNoneTitle,
    string TrackNoneText,
    string TrackNumber,
    string TrackNumberPlaceholder,
    string TrackNumberHint,
    string TrackPhone,
    string TrackPhonePlaceholder,
    string TrackPhoneHint,
    string TrackSubmit,
    string TrackHelp)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        RespectNullableAnnotations = true,
        // Without this a key missing from the file is not an error: the text just becomes null.
        RespectRequiredConstructorParameters = true,
    };

    public static string FilePath => Path.Combine(AppContext.BaseDirectory, "Content", "orders.json");

    public static OrdersContent Load(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<OrdersContent>(File.ReadAllText(path), JsonOptions)
                ?? throw new InvalidOperationException("the file is empty.");
        }
        catch (Exception e) when (e is IOException or JsonException or InvalidOperationException)
        {
            throw new InvalidOperationException($"Cannot read {path}: {e.Message}", e);
        }
    }
}
