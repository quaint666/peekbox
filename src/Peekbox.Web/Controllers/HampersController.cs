using Microsoft.AspNetCore.Mvc;
using Peekbox.Web.Content;
using Peekbox.Web.Models;
using Peekbox.Web.Navigation;
using Peekbox.Web.Services;

namespace Peekbox.Web.Controllers;

public class HampersController(ReadyHampers readyHampers, HamperService hampers, OccasionsContent texts) : Controller
{
    // The page of one ready hamper (/hop/an-khang): its photo, the strip of its items, the packing slip and the other hampers of the same budget (F15). "from" is the occasion the visitor
    // came from; anything else, or an occasion the hamper is not in, falls back to the hamper's first occasion.
    [HttpGet(SiteLinks.HampersPath + "/{slug}")]
    [HttpHead(SiteLinks.HampersPath + "/{slug}")]
    public async Task<IActionResult> Index(string slug, string? from, CancellationToken cancellationToken)
    {
        var card = await readyHampers.FindAsync(slug, cancellationToken);
        if (card is null)
        {
            return NotFound();
        }

        var occasionId = from is not null && card.OccasionIds.Contains(from) ? from : card.OccasionIds[0];
        var page = await readyHampers.PageAsync(occasionId, cancellationToken);
        if (page is null)
        {
            return NotFound();
        }

        // The other hampers of the same budget, in the order of the occasion page's grid (cheapest first).
        var all = page.Hampers;
        var others = all.Where(h => h.BudgetVnd == card.BudgetVnd && h.Slug != slug).Take(HamperViewModel.OthersShown).ToList();
        var hamper = await hampers.FindAsync(HamperCookie.Read(Request), cancellationToken);
        var box = hamper is null ? null : await hampers.BoxAsync(hamper, cancellationToken);
        return View(new HamperViewModel(card, page.Occasion, others, all.Count, box, texts));
    }
}
