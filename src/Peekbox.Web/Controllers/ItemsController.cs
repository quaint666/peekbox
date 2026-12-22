using Microsoft.AspNetCore.Mvc;
using Peekbox.Web.Models;
using Peekbox.Web.Navigation;
using Peekbox.Web.Services;

namespace Peekbox.Web.Controllers;

public class ItemsController(BuilderLimits limits, HamperService hampers, ItemCatalog catalog, Reviews reviews, RateLimits rateLimits) : Controller
{
    private const int TogetherCount = 4;

    // The page of one item: /items/tra-sen (F26 to F28). An unknown slug is a 404. The add control posts to
    // /builder/quantity, which brings the visitor back here.
    [HttpGet(SiteLinks.ItemsPath + "/{slug}")]
    [HttpHead(SiteLinks.ItemsPath + "/{slug}")]
    public async Task<IActionResult> Index(string slug, CancellationToken cancellationToken)
    {
        var item = await catalog.FindAsync(slug, cancellationToken);
        if (item is null)
        {
            return NotFound();
        }

        return await PageAsync(item, null, [], false, TempData["reviewNotice"] as string, cancellationToken);
    }

    // F30 (wave 4b): a customer with a delivered order that holds this item writes a review; it shows after a Manager approves it.
    // The limit of the track page counts every try, so numbers and phones cannot be tried one after another.
    [HttpPost(SiteLinks.ItemsPath + "/{slug}/review")]
    public async Task<IActionResult> Review(string slug, string? number, string? phone, string? rating, string? name, string? text, CancellationToken cancellationToken)
    {
        var item = await catalog.FindAsync(slug, cancellationToken);
        if (item is null)
        {
            return NotFound();
        }

        var form = new ReviewForm(number, phone, rating, name, text);
        if (!rateLimits.TryTrack(HttpContext))
        {
            Response.StatusCode = StatusCodes.Status429TooManyRequests;
            return await PageAsync(item, form, ["Bạn đã thử quá nhiều lần. Vui lòng thử lại sau ít phút."], false, null, cancellationToken);
        }

        var result = await reviews.SubmitAsync(slug, form, cancellationToken);
        switch (result.Outcome)
        {
            case ReviewSubmit.Created:
                TempData["reviewNotice"] = "Cảm ơn bạn. Đánh giá sẽ hiện trên trang sau khi cửa hàng duyệt.";
                return LocalRedirect(SiteLinks.Item(slug) + Anchors.Link(Anchors.ItemReviews));
            case ReviewSubmit.Already:
                return await PageAsync(item, form, ["Đơn hàng này đã có đánh giá cho món này rồi."], false, null, cancellationToken);
            case ReviewSubmit.NotFound:
                return await PageAsync(item, form, [], true, null, cancellationToken);
            default:
                return await PageAsync(item, form, result.Problems, false, null, cancellationToken);
        }
    }

    private async Task<IActionResult> PageAsync(ItemDetail item, ReviewForm? typed, IReadOnlyList<string> problems, bool notFound, string? notice, CancellationToken cancellationToken)
    {
        var hamper = await hampers.FindAsync(HamperCookie.Read(Request), cancellationToken);
        var box = hamper is not null && limits.ItemsOpen(hamper.DeliveryDate) ? await hampers.BoxAsync(hamper, cancellationToken) : null;
        var box2 = new ReviewsBox(await reviews.StatsAsync(item.Slug, cancellationToken), await reviews.ForItemAsync(item.Slug, cancellationToken), notice, problems, typed, notFound);
        return View("Index", new ItemViewModel(item, box, box2, box is null ? [] : await catalog.TogetherAsync(item, box, TogetherCount, cancellationToken)));
    }
}
