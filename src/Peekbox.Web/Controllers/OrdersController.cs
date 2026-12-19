using System.Text;
using Microsoft.AspNetCore.Mvc;
using Peekbox.Web.Models;
using Peekbox.Web.Navigation;
using Peekbox.Web.Services;
using Peekbox.Web.Services.ZaloPay;

namespace Peekbox.Web.Controllers;

// An order's own page (F51), opened only by its secret token: the address checkout sends the visitor to, and later the
// link in the email (F61) and the track page (F60). Anyone with the address can read it, like a parcel link, so it is
// kept out of search engines (noindex), out of other sites' logs (Referrer-Policy: no-referrer, on every page) and out
// of shared caches (no-store).
public class OrdersController(OrderService orders, ZaloPayPayments zaloPay, RateLimits rateLimits, TimeProvider clock, HamperService hampers, BuilderLimits limits) : Controller
{
    [HttpGet(SiteLinks.OrdersPath + "/{token}")]
    [HttpHead(SiteLinks.OrdersPath + "/{token}")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Show(string token, CancellationToken cancellationToken)
    {
        var order = await orders.FindAsync(token, cancellationToken);
        if (order is null)
        {
            return NotFound();
        }

        ViewData["NoIndex"] = true;
        // "Đặt lại hộp này": what is short today, and whether the visitor's own box holds items (then the button asks first).
        ViewData["AgainShort"] = await hampers.ShortOfAsync(order, cancellationToken);
        var own = await hampers.FindAsync(HamperCookie.Read(Request), cancellationToken);
        ViewData["AgainBoxCount"] = own is null ? 0 : (await hampers.BoxAsync(own, cancellationToken)).Count;
        // The payment link and the notice are shown once, right after the click that made them (TempData).
        return View(new OrderPageModel(
            order, await orders.ImagesAsync(order, cancellationToken), TempData[PayUrlKey] as string, zaloPay.IsOn, TempData[PayNoticeKey] as string));
    }

    // Wave 5: "Đặt lại hộp này". Nothing is replaced without the visitor saying so (the box holds items and the form did not come from
    // "Thay hộp", replace=true), and nothing is put in the box when an item is short today: the visitor goes back to the order page, which
    // says why. The way back is built from the order's token, never taken from the request.
    [HttpPost(SiteLinks.OrdersPath + "/{token}/again")]
    public async Task<IActionResult> Again(string token, bool replace = false, CancellationToken cancellationToken = default)
    {
        var order = await orders.FindAsync(token, cancellationToken);
        if (order is null)
        {
            return NotFound();
        }

        var hamper = await hampers.FindAsync(HamperCookie.Read(Request), cancellationToken);
        var hasItems = hamper is not null && (await hampers.BoxAsync(hamper, cancellationToken)).Lines.Count > 0;
        if ((await hampers.ShortOfAsync(order, cancellationToken)).Count > 0 || (hasItems && !replace))
        {
            return LocalRedirect(SiteLinks.Order(token));
        }

        if (hamper is null && !rateLimits.TryNewHamper(HttpContext))
        {
            return this.TooManyNewHampers();
        }

        hamper = await hampers.UseOrderAsync(hamper, order, cancellationToken);
        HamperCookie.Write(Response, hamper.Token);
        TempData[OccasionsController.UsedHamperKey] = System.Text.Json.JsonSerializer.Serialize(new UsedHamper($"Đơn {order.Number}", order.Items.Sum(i => i.Quantity)));
        return LocalRedirect(limits.ItemsOpen(hamper.DeliveryDate) ? SiteLinks.BuilderItemsPath + Anchors.Link(Anchors.Items) : SiteLinks.Builder.Href);
    }

    // Wave 5: the delivery day for the visitor's calendar. Same secret address as the order page; an order with no delivery left
    // to remember (cancelled, delivered) has no file.
    [HttpGet(SiteLinks.OrdersPath + "/{token}/delivery.ics")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Calendar(string token, CancellationToken cancellationToken)
    {
        var order = await orders.FindAsync(token, cancellationToken);
        if (order is null || !DeliveryCalendar.Applies(order))
        {
            return NotFound();
        }

        Response.Headers["X-Robots-Tag"] = "noindex";
        return File(Encoding.UTF8.GetBytes(DeliveryCalendar.Build(order, clock.GetUtcNow())), "text/calendar; charset=utf-8", DeliveryCalendar.FileName(order));
    }

    // F49: the payment-failed page. Only for an order whose ZaloPay payment failed; any other order (paid, cash,
    // cancelled) goes to its own page, so the page cannot be used to read orders nobody linked to it.
    [HttpGet(SiteLinks.OrdersPath + "/{token}/payment")]
    [HttpHead(SiteLinks.OrdersPath + "/{token}/payment")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Payment(string token, CancellationToken cancellationToken)
    {
        var order = await orders.FindAsync(token, cancellationToken);
        if (order is null)
        {
            return NotFound();
        }

        if (!OrderPageModel.PaymentFailed(order))
        {
            return LocalRedirect(SiteLinks.Order(order.Token));
        }

        ViewData["NoIndex"] = true;
        ViewData["StillFailed"] = TempData.ContainsKey(StillFailedKey);
        ViewData["ZaloPayOn"] = zaloPay.IsOn;
        return View(new OrderPageModel(order, new Dictionary<int, string>()));
    }

    [HttpPost(SiteLinks.OrdersPath + "/{token}/payment/retry")]
    public async Task<IActionResult> Retry(string token, CancellationToken cancellationToken)
    {
        if (zaloPay.IsOn)
        {
            return await StartAsync(token, cancellationToken);
        }

        var fix = await orders.RetryPaymentAsync(token, cancellationToken);
        if (fix == PaymentFix.StillFailed)
        {
            TempData[StillFailedKey] = true;
            return LocalRedirect(SiteLinks.OrderPayment(token));
        }

        return LocalRedirect(SiteLinks.Order(token));
    }

    // ZaloPay mode: a new payment attempt, then the order page with the link to pay (a link, not a redirect from this form, so the
    // site's form-action rule is not in the way). Reached from the order page's button and from "Thử thanh toán lại".
    [HttpPost(SiteLinks.OrdersPath + "/{token}/payment/start")]
    public async Task<IActionResult> StartAsync(string token, CancellationToken cancellationToken)
    {
        if (!rateLimits.TryOrder(HttpContext))
        {
            TempData[PayNoticeKey] = TooManyTries;
            return LocalRedirect(SiteLinks.Order(token));
        }

        var start = await zaloPay.StartAsync(token, cancellationToken);
        switch (start.Outcome)
        {
            case StartOutcome.Started:
                TempData[PayUrlKey] = start.Url;
                return LocalRedirect(SiteLinks.Order(token));
            case StartOutcome.Unavailable:
                TempData[StillFailedKey] = true;
                return LocalRedirect(SiteLinks.OrderPayment(token));
            default:
                return LocalRedirect(SiteLinks.Order(token));
        }
    }

    // "Tôi đã thanh toán": asks ZaloPay what happened; the click alone never marks anything paid.
    [HttpPost(SiteLinks.OrdersPath + "/{token}/payment/verify")]
    public async Task<IActionResult> Verify(string token, CancellationToken cancellationToken)
    {
        if (!rateLimits.TryOrder(HttpContext))
        {
            TempData[PayNoticeKey] = TooManyTries;
            return LocalRedirect(SiteLinks.Order(token));
        }

        TempData[PayNoticeKey] = await zaloPay.ConfirmAsync(token, cancellationToken) switch
        {
            PayCheck.Paid => "Đã nhận được thanh toán của bạn, cảm ơn bạn.",
            PayCheck.NotYet => "ZaloPay chưa báo đơn này đã được thanh toán. Nếu bạn vừa trả xong, hãy đợi một chút rồi bấm lại.",
            PayCheck.Unavailable => "Chưa kết nối được ZaloPay để kiểm tra. Bạn thử lại sau ít phút.",
            _ => null,
        };
        return LocalRedirect(SiteLinks.Order(token));
    }

    [HttpPost(SiteLinks.OrdersPath + "/{token}/payment/cash")]
    public async Task<IActionResult> Cash(string token, CancellationToken cancellationToken)
    {
        await orders.SwitchToCashAsync(token, cancellationToken);
        return LocalRedirect(SiteLinks.Order(token));
    }

    private const string StillFailedKey = "paymentStillFailed";
    private const string PayUrlKey = "payUrl";
    private const string PayNoticeKey = "payNotice";
    private const string TooManyTries = "Bạn đã thử quá nhiều lần. Vui lòng thử lại sau ít phút.";
}
