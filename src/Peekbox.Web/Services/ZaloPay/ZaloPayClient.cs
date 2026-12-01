using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Peekbox.Web.Services.ZaloPay;

// ZaloPay's answer to "create": ReturnCode 1 is success and then OrderUrl is where the customer pays.
public sealed record ZaloPayCreated(int ReturnCode, string Message, string? OrderUrl, int SubReturnCode = 0, string SubMessage = "")
{
    public bool Succeeded => ReturnCode == 1 && !string.IsNullOrEmpty(OrderUrl);
}

// ZaloPay's answer to "query": ReturnCode 1 means paid; IsProcessing means it has not finished yet (neither paid nor failed).
public sealed record ZaloPayQueried(int ReturnCode, bool IsProcessing, long Amount, string? ZpTransId, string Message = "", int SubReturnCode = 0, string SubMessage = "")
{
    public bool Paid => ReturnCode == 1;
}

// Why a call to ZaloPay did not give an answer (it timed out, the network failed, it said something that is not JSON).
// The message never holds a key.
public sealed class ZaloPayUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

// The two calls the shop makes (the third, the callback, comes to us). Behind an interface so the tests answer instead of ZaloPay.
public interface IZaloPayGateway
{
    Task<ZaloPayCreated> CreateAsync(string appTransId, long amount, string description, string callbackUrl, int expireSeconds, CancellationToken cancellationToken = default);

    Task<ZaloPayQueried> QueryAsync(string appTransId, CancellationToken cancellationToken = default);
}

// Calls ZaloPay's v2 API. A call that hangs would hold the visitor's request open, so each is cut off after the timeout (6 seconds); a cut-off, a
// network failure and a bad answer all become one ZaloPayUnavailableException. Bloomy's recipe, decision 2026-11-30.
public sealed class ZaloPayClient(HttpClient http, ZaloPayOptions options, TimeProvider clock, TimeSpan? timeout = null) : IZaloPayGateway
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(6);

    private readonly TimeSpan _timeout = timeout ?? DefaultTimeout;

    // STAGING EXPERIMENT (2026-12-01, do not promote): Bloomy's create request has no expiry and works on the same ZaloPay sandbox app,
    // while ours (with it) ends on ZaloPay's page with "system error". Sent again once the cause is found.
    private const bool SendExpiry = false;

    private const string AppUser = "guest";   // no customer accounts, so there is no real user id to send

    private sealed record CreateRequest(
        [property: JsonPropertyName("app_id")] long AppId, [property: JsonPropertyName("app_user")] string AppUser,
        [property: JsonPropertyName("app_trans_id")] string AppTransId, [property: JsonPropertyName("app_time")] long AppTime,
        [property: JsonPropertyName("amount")] long Amount, [property: JsonPropertyName("description")] string Description,
        [property: JsonPropertyName("embed_data")] string EmbedData, [property: JsonPropertyName("item")] string Item,
        [property: JsonPropertyName("callback_url")] string CallbackUrl, [property: JsonPropertyName("expire_duration_seconds"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? ExpireSeconds,
        [property: JsonPropertyName("mac")] string Mac);

    private sealed record QueryRequest(
        [property: JsonPropertyName("app_id")] long AppId, [property: JsonPropertyName("app_trans_id")] string AppTransId,
        [property: JsonPropertyName("mac")] string Mac);

    public async Task<ZaloPayCreated> CreateAsync(string appTransId, long amount, string description, string callbackUrl, int expireSeconds, CancellationToken cancellationToken = default)
    {
        const string embedData = "{}";
        const string item = "[]";
        var appTime = clock.GetUtcNow().ToUnixTimeMilliseconds();
        var body = new CreateRequest(
            options.AppId, AppUser, appTransId, appTime, amount, description, embedData, item, callbackUrl, SendExpiry ? expireSeconds : null,
            ZaloPaySigner.Create(options, appTransId, AppUser, amount, appTime, embedData, item));

        var json = await PostAsync("v2/create", body, cancellationToken);
        return new ZaloPayCreated(Int(json, "return_code"), Words(json, "return_message"), Text(json, "order_url"), Int(json, "sub_return_code"), Words(json, "sub_return_message"));
    }

    public async Task<ZaloPayQueried> QueryAsync(string appTransId, CancellationToken cancellationToken = default)
    {
        var body = new QueryRequest(options.AppId, appTransId, ZaloPaySigner.Query(options, appTransId));
        var json = await PostAsync("v2/query", body, cancellationToken);
        return new ZaloPayQueried(Int(json, "return_code"), Bool(json, "is_processing"), Long(json, "amount"), Text(json, "zp_trans_id"), Words(json, "return_message"), Int(json, "sub_return_code"), Words(json, "sub_return_message"));
    }

    private async Task<JsonElement> PostAsync<T>(string path, T body, CancellationToken cancellationToken)
    {
        try
        {
            using var cutOff = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cutOff.CancelAfter(_timeout);
            using var response = await http.PostAsJsonAsync(new Uri(new Uri(options.Endpoint + "/"), path), body, cutOff.Token);
            if (!response.IsSuccessStatusCode)
            {
                throw new ZaloPayUnavailableException($"ZaloPay {path} answered HTTP {(int)response.StatusCode}.");
            }

            var json = await response.Content.ReadFromJsonAsync<JsonElement>(cutOff.Token);
            return json.ValueKind == JsonValueKind.Object ? json : throw new ZaloPayUnavailableException($"ZaloPay {path} did not answer with a JSON object.");
        }
        catch (ZaloPayUnavailableException)
        {
            throw;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ZaloPayUnavailableException($"ZaloPay {path} did not answer in {_timeout.TotalSeconds:0.##} seconds.");
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or NotSupportedException)
        {
            throw new ZaloPayUnavailableException($"ZaloPay {path} could not be reached or answered something unreadable ({ex.GetType().Name}).", ex);
        }
    }

    private static int Int(JsonElement json, string name) =>
        json.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : 0;

    private static long Long(JsonElement json, string name) =>
        json.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : 0;

    private static bool Bool(JsonElement json, string name) =>
        json.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    // ZaloPay's own explanation of an answer, for the log: text only, cut short (it is never shown to a customer).
    private static string Words(JsonElement json, string name) =>
        Text(json, name) is { } text ? (text.Length > 200 ? text[..200] : text) : "";

    // zp_trans_id arrives as a number in some answers and as a text in others: read both as text.
    private static string? Text(JsonElement json, string name) =>
        !json.TryGetProperty(name, out var v) ? null
        : v.ValueKind == JsonValueKind.String ? v.GetString()
        : v.ValueKind == JsonValueKind.Number ? v.GetRawText()
        : null;
}

// The id of one payment attempt: "yymmdd_pk<orderId>_milliseconds", the Vietnam date first (ZaloPay's rule), and a new one for every
// attempt, so a retry never meets an id ZaloPay has already seen. "pk" is Peekbox's own mark (decision 2026-12-01): another shop on
// the same ZaloPay app builds "yymmdd_<orderId>_<ms>", and ids must be unique per app, so without the mark two shops could meet.
public static class AppTransId
{
    public const int MaxLength = 40;

    // What comes before the order number; the callback only maps an id back to an order when it carries it.
    // STAGING EXPERIMENT (2026-12-01, do not promote): empty, so the id is Bloomy's shape (digits and underscores only). With no mark
    // another shop on the same ZaloPay app can meet our ids again, and the callback fallback matches theirs. To be restored, as a
    // numeric mark, once the cause of ZaloPay's "system error" page is known.
    public const string Mark = "";

    public static string New(DateOnly vietnamDay, int orderId, DateTimeOffset now) =>
        $"{vietnamDay:yyMMdd}_{Mark}{orderId}_{now.ToUnixTimeMilliseconds()}";

    // When an attempt was made, read back from its id (null when the id is not one of ours).
    public static DateTimeOffset? TimeOf(string? appTransId) =>
        appTransId?.Split('_') is [_, _, var ms] && long.TryParse(ms, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var millis)
            && millis <= DateTimeOffset.MaxValue.ToUnixTimeMilliseconds()
            ? DateTimeOffset.FromUnixTimeMilliseconds(millis)
            : null;
}
