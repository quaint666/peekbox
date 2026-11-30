using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Peekbox.Web.Navigation;
using Peekbox.Web.Services.ZaloPay;

namespace Peekbox.Web.Controllers;

// ZaloPay calls this when a payment is made (the callback, "IPN"); it is a server calling a server, not a visitor's browser, so
// it has no anti-forgery token (the signature on the body is what proves who sent it) and sends neither Origin nor Sec-Fetch-Site,
// which the cross-site check lets through. The answer is JSON in the shape ZaloPay documents. Whatever happens it is never a page:
// a body that is not what ZaloPay sends is answered -1 ("do not send again"), and only a failure of ours is 0 ("send again").
public class PaymentsController(ZaloPayPayments payments, ILogger<PaymentsController> logger) : Controller
{
    private const int MaxBodyBytes = 16 * 1024;

    [HttpPost(SiteLinks.ZaloPayCallbackPath)]
    [IgnoreAntiforgeryToken]
    [RequestSizeLimit(MaxBodyBytes)]
    public async Task<IActionResult> ZaloPayCallback(CancellationToken cancellationToken)
    {
        try
        {
            string? data = null;
            string? mac = null;
            try
            {
                using var json = await JsonDocument.ParseAsync(Request.Body, cancellationToken: cancellationToken);
                if (json.RootElement.ValueKind == JsonValueKind.Object)
                {
                    data = json.RootElement.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null;
                    mac = json.RootElement.TryGetProperty("mac", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null;
                }
            }
            catch (JsonException)
            {
                // Not JSON: answered below as an invalid request.
            }

            var answer = await payments.HandleCallbackAsync(data, mac, cancellationToken);
            return Json(new Dictionary<string, object> { ["return_code"] = answer.Code, ["return_message"] = answer.Message });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "ZaloPay callback failed on our side; asking ZaloPay to send it again.");
            return Json(new Dictionary<string, object> { ["return_code"] = 0, ["return_message"] = "temporary error" });
        }
    }
}
