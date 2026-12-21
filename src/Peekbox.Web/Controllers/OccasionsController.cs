using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Peekbox.Web.Content;
using Peekbox.Web.Models;
using Peekbox.Web.Navigation;
using Peekbox.Web.Services;

namespace Peekbox.Web.Controllers;

public class OccasionsController(ReadyHampers readyHampers, HamperService hampers, BuilderLimits limits, RateLimits rateLimits, OccasionsContent texts) : Controller
{
    // TempData key: read once by BuilderController.Index, which says what was put in the box.
    public const string UsedHamperKey = "UsedHamper";

    // One occasion page (/dip/tet): the hampers Peekbox put together for it, cheapest first, and the slip of one (F15). A budget
    // that is not one of the occasion's is "all", and a hamper that is not among those shown is the cheapest shown; neither
    // value is ever printed back. A value that is not a number at all is a 400 (RefuseUnboundValuesFilter).
    [HttpGet(SiteLinks.OccasionsPath + "/{id}")]
    [HttpHead(SiteLinks.OccasionsPath + "/{id}")]
    public async Task<IActionResult> Index(string id, [FromQuery(Name = "ngan-sach")] long? nganSach, string? hop, CancellationToken cancellationToken)
    {
        var page = await readyHampers.PageAsync(id, cancellationToken);
        // An occasion with no hampers has nothing to show: it is not found, like an address that is no occasion.
        if (page is null || page.Groups.Count == 0)
        {
            return NotFound();
        }

        var tiers = page.Groups.Select(g => g.BudgetVnd).ToList();
        var tier = nganSach is { } asked && tiers.Contains(asked) ? asked : 0;
        var cards = page.Hampers.Where(c => tier == 0 || c.BudgetVnd == tier).ToList();
        var selected = cards.FirstOrDefault(c => c.Slug == hop) ?? cards[0];

        var hamper = await hampers.FindAsync(HamperCookie.Read(Request), cancellationToken);
        var box = hamper is null ? null : await hampers.BoxAsync(hamper, cancellationToken);
        return View(new OccasionViewModel(page, box, tiers, tier, cards, selected, texts));
    }

    // "Chọn hộp này" (F15). Nothing is replaced without the visitor saying so: when the box already holds items and the
    // form did not come from "Thay hộp" (replace=true), or the hamper has an item that is short, the visitor goes back to
    // the hamper's slip, where the page now asks or says why. The way back is built from the hamper's own occasions, never taken
    // from the request as an address.
    [HttpPost(SiteLinks.UseHamperPath)]
    public async Task<IActionResult> Use(string? slug, string? from, bool replace = false, bool detail = false, CancellationToken cancellationToken = default)
    {
        var card = string.IsNullOrEmpty(slug) ? null : await readyHampers.FindAsync(slug, cancellationToken);
        if (card is null)
        {
            return NotFound();
        }

        // From an occasion page the visitor goes back to the hamper's slip; from the hamper's own page (detail), to that page with
        // the same "from".
        var known = card.OccasionIds.Contains(from);
        var back = detail
            ? SiteLinks.Hamper(card.Slug, known ? from : null)
            : SiteLinks.Occasion(known ? from! : card.OccasionIds[0], slug: card.Slug) + Anchors.Link(Anchors.HamperSlip);
        var hamper = await hampers.FindAsync(HamperCookie.Read(Request), cancellationToken);
        var hasItems = hamper is not null && (await hampers.BoxAsync(hamper, cancellationToken)).Lines.Count > 0;
        if (card.SoldOut.Count > 0 || (hasItems && !replace))
        {
            return LocalRedirect(back);
        }

        if (hamper is null && !rateLimits.TryNewHamper(HttpContext))
        {
            return this.TooManyNewHampers();
        }

        hamper = await hampers.UseReadyHamperAsync(hamper, card, cancellationToken);
        HamperCookie.Write(Response, hamper.Token);
        TempData[UsedHamperKey] = JsonSerializer.Serialize(new UsedHamper(card.Name, card.Count));
        // With a date that can be delivered the visitor lands on the items; without one, on step 1 to pick it.
        return LocalRedirect(limits.ItemsOpen(hamper.DeliveryDate) ? SiteLinks.BuilderItemsPath + Anchors.Link(Anchors.Items) : SiteLinks.Builder.Href);
    }
}
