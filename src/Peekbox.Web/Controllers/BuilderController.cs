using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.WebUtilities;
using Peekbox.Web.Content;
using Peekbox.Web.Data;
using Peekbox.Web.Formatting;
using Peekbox.Web.Models;
using Peekbox.Web.Navigation;
using Peekbox.Web.Services;

namespace Peekbox.Web.Controllers;

public class BuilderController(BuilderLimits limits, HamperService hampers, ItemCatalog catalog, RateLimits rateLimits, DeliveryCapacity capacity, HomeContent home, CurrentBanner banner) : Controller
{
    // Step 1 (/builder, 2026-12-19 redesign): the budget and the delivery date. The fields show what is
    // saved (found by the cookie), or are empty: nothing is filled in for the visitor. HEAD as well, as link checkers and uptime monitors ask.
    [HttpGet(SiteLinks.BuilderPath)]
    [HttpHead(SiteLinks.BuilderPath)]
    public async Task<IActionResult> Budget(string? from = null, string? on = null, CancellationToken cancellationToken = default)
    {
        var hamper = await hampers.FindAsync(HamperCookie.Read(Request), cancellationToken);
        var used = TempData[OccasionsController.UsedHamperKey] is string json ? System.Text.Json.JsonSerializer.Deserialize<UsedHamper>(json) : null;
        return View("Budget", await BudgetPageAsync(new BudgetPage
        {
            BudgetText = hamper is null ? "" : Vnd.Format(hamper.BudgetVnd),
            DateText = hamper?.DeliveryDate is { } d ? VnDate.Day(d) : "",
            // The cookie lasts 180 days, so a date saved earlier can be today or in the past by now: the same warning as
            // typing such a date (decision 2026-11-16).
            DateProblem = hamper?.DeliveryDate < limits.Earliest ? DateProblem.TooEarly : DateProblem.None,
            UsedHamper = used,
            ReturnToItem = await ReturnItemAsync(from, on, cancellationToken),
        }, cancellationToken));
    }

    // The item page's "Đặt ngân sách và ngày giao" sends from=item&on={slug}; step 1 then returns there after the save. "on" is
    // looked up, never used as an address: only the slug of a real item gets through (null for anything else), and a made-up
    // value is not even kept in the form. The shape check first, so a value the database cannot read never reaches it.
    private async Task<string?> ReturnItemAsync(string? from, string? on, CancellationToken cancellationToken) =>
        from == ReturnTo.Item.Value() && on is { Length: > 0 and <= 100 } && on.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-')
            && await catalog.FindAsync(on, cancellationToken) is { } item
            ? item.Slug
            : null;

    // The parts of step 1 that come from the data: the next days with "Kín" and the occasion of "Hoặc chọn một hộp có sẵn".
    private async Task<BudgetPage> BudgetPageAsync(BudgetPage page, CancellationToken cancellationToken)
    {
        var season = SeasonOccasion();
        return page with
        {
            ShownBudgetVnd = limits.ParseBudget(page.BudgetText, out var amount) == BudgetProblem.None ? amount : null,
            ShownDate = page.DateProblem == DateProblem.None && limits.ParseDate(page.DateText, out var day) == DateProblem.None ? day : null,
            Days = await capacity.DaysAsync(limits.Earliest, BudgetPage.DayChips, cancellationToken),
            ReadyOccasion = season,
            Today = limits.Today,
            Earliest = limits.Earliest,
            Latest = limits.Latest,
        };
    }

    // The occasion the ready-hamper links of steps 1 and 2 open: the banner's, else the season's (home.json).
    private string SeasonOccasion() => home.Occasions.FirstOrDefault(o => o.Id == banner.Active?.OccasionId)?.Id ?? home.SeasonOccasion;

    // Step 2 (/builder/chon-mon): the items. Without a saved budget and a date that can still be delivered there is
    // nothing to choose from yet: back to step 1. The filter form sends the category, the "only items in date" checkbox,
    // the search words (q), the sort, the ticked prices, brands and origins, and n (how many a grid shows) in the address
    // (ItemListQuery writes it).
    [HttpGet(SiteLinks.BuilderItemsPath)]
    [HttpHead(SiteLinks.BuilderItemsPath)]
    public async Task<IActionResult> Index(string? category, string? q, string? sort, string[]? price, string[]? brand, string[]? origin, int? n, bool inDate = true, bool fit = false, CancellationToken cancellationToken = default)
    {
        var usedJson = TempData[OccasionsController.UsedHamperKey] as string;
        var used = usedJson is null ? null : System.Text.Json.JsonSerializer.Deserialize<UsedHamper>(usedJson);
        var hamper = await hampers.FindAsync(HamperCookie.Read(Request), cancellationToken);
        if (hamper is null || !ItemsOpen(hamper))
        {
            if (usedJson is not null)
            {
                TempData[OccasionsController.UsedHamperKey] = usedJson;   // still to be said on step 1
            }

            return LocalRedirect(SiteLinks.Builder.Href);
        }

        var model = await WithItemsAsync(hamper, new BuilderViewModel
        {
            BudgetText = Vnd.Format(hamper.BudgetVnd),
            DeliveryDateText = hamper.DeliveryDate?.ToString(BuilderLimits.DateFormat, CultureInfo.InvariantCulture) ?? "",
            UsedHamper = used,
            ReadyOccasion = SeasonOccasion(),
        }, new ItemFilter(category, inDate, q, sort, fit, price, brand, origin, n), cancellationToken);
        return View(model);
    }

    // How many day chips the builder shows, from the earliest day that can be delivered.
    private const int DayChips = 10;

    private async Task<IReadOnlyList<DayChoice>> DaysAsync(CancellationToken cancellationToken) =>
        await capacity.DaysAsync(limits.Earliest, DayChips, cancellationToken);

    private bool ItemsOpen(Hamper? hamper) => limits.ItemsOpen(hamper?.DeliveryDate);

    private async Task<BuilderViewModel> WithItemsAsync(Hamper? hamper, BuilderViewModel model, ItemFilter filter, CancellationToken cancellationToken)
    {
        model = model with { Days = await DaysAsync(cancellationToken) };
        if (hamper is null || !ItemsOpen(hamper))
        {
            return model;
        }

        var box = await hampers.BoxAsync(hamper, cancellationToken);
        return model with
        {
            SavedDeliveryDate = hamper.DeliveryDate,
            Items = await catalog.ListAsync(hamper.DeliveryDate!.Value, filter, box, cancellationToken),
            Box = box,
            // Step 3 opens once the box holds an item.
            Packagings = box.Lines.Count > 0 ? box.PackagingOptions : [],
        };
    }

    // The visitor's hamper when its items can be chosen, with its box; null otherwise.
    private async Task<(Hamper Hamper, Box Box)?> OpenBoxAsync(CancellationToken cancellationToken)
    {
        var hamper = await hampers.FindAsync(HamperCookie.Read(Request), cancellationToken);
        return hamper is not null && ItemsOpen(hamper) ? (hamper, await hampers.BoxAsync(hamper, cancellationToken)) : null;
    }

    // Step 3 (F33): the packaging radios. With scripts, builder.ts sends the form whenever the choice changes; without,
    // a "Lưu" button does. "Tiếp tục" (F24) is a button of this same form with next=review, so continuing always saves
    // the choice on screen first. Nothing is saved while the box is empty (the step is locked then), nor a packaging that
    // does not fit in the budget (decision 2026-12-20): the page shows that one turned off, and comes back unchanged.
    [HttpPost(SiteLinks.PackagingPath)]
    public async Task<IActionResult> Packaging(string? packaging, ReturnTo next, CancellationToken cancellationToken)
    {
        var open = await OpenBoxAsync(cancellationToken);
        if (open is not { } o || o.Box.Lines.Count == 0)
        {
            return LocalRedirect(SiteLinks.Builder.Href);
        }

        var change = string.IsNullOrEmpty(packaging) ? PackagingChange.Done : await hampers.SetPackagingAsync(o.Hamper, packaging, cancellationToken);
        if (change == PackagingChange.UnknownPackaging)
        {
            return NotFound();
        }

        if (change == PackagingChange.OverBudget)
        {
            return LocalRedirect(next == ReturnTo.Review ? SiteLinks.ReviewPath + Anchors.Link(Anchors.ReviewPackaging) : SiteLinks.BuilderItemsPath + Anchors.Link(Anchors.Packaging));
        }

        HamperCookie.Write(Response, o.Hamper.Token);   // a change of the box starts the cookie's time again (HamperCookie)

        return LocalRedirect(next == ReturnTo.Review ? SiteLinks.ReviewPath : SiteLinks.BuilderItemsPath + Anchors.Link(Anchors.Packaging));
    }

    // Step 3 (F34 to F36): the box, editable (decision 2026-12-21). Without a hamper whose items can be chosen there is
    // nothing to review: back to step 1. An empty box has its own page.
    [HttpGet(SiteLinks.ReviewPath)]
    [HttpHead(SiteLinks.ReviewPath)]
    public async Task<IActionResult> Review(CancellationToken cancellationToken)
    {
        var open = await OpenBoxAsync(cancellationToken);
        if (open is not { } o)
        {
            return LocalRedirect(SiteLinks.Builder.Href);
        }

        return View(new ReviewPage(o.Box, SeasonOccasion(), limits.Today));
    }

    // "Bỏ món hết hạn" on the review page: every line that expires before the delivery day goes, without asking (the
    // alert above the button names them).
    [HttpPost(SiteLinks.ReviewDropLatePath)]
    public async Task<IActionResult> DropLate(ReturnTo from = ReturnTo.Review, CancellationToken cancellationToken = default)
    {
        var open = await OpenBoxAsync(cancellationToken);
        if (open is not { } o)
        {
            return LocalRedirect(SiteLinks.Builder.Href);
        }

        await hampers.RemoveLateAsync(o.Hamper, o.Box, cancellationToken);
        HamperCookie.Write(Response, o.Hamper.Token);
        return LocalRedirect(from == ReturnTo.Cart ? SiteLinks.Cart.Href : SiteLinks.ReviewPath);   // the alert is on both pages: back to the one it was pressed on
    }

    // "Thêm", − and + on a card, in "Hộp của bạn" or on the item page (F20, F28), and "Bỏ món này" on the review page
    // (F35). The form sends the item and the new amount; the address keeps the filters, so the visitor comes back to the
    // same list, at the same card (post, then redirect). From the item page (from=item) the visitor goes back to that
    // item, from the review page (from=review) to the review page: the address is built here, never taken from the
    // request, so it cannot send anyone elsewhere. The amount is checked again here: a
    // button the page showed as off, or a made-up request, changes nothing. An amount that is not a number is refused:
    // bound as 0, it would take the item out.
    [HttpPost(SiteLinks.QuantityPath)]
    public async Task<IActionResult> Quantity(string? slug, [BindRequired] int quantity, string? category, string? q, string? sort, string[]? price, string[]? brand, string[]? origin, int? n, ReturnTo from = ReturnTo.Builder, bool inDate = true, bool fit = false, string? on = null, CancellationToken cancellationToken = default)
    {
        var hamper = await hampers.FindAsync(HamperCookie.Read(Request), cancellationToken);
        if (hamper is not null && ItemsOpen(hamper) && !string.IsNullOrEmpty(slug))
        {
            if (await hampers.SetQuantityAsync(hamper, slug, quantity, cancellationToken) == QuantityChange.UnknownItem)
            {
                return NotFound();
            }

            HamperCookie.Write(Response, hamper.Token);   // a change of the box starts the cookie's time again (HamperCookie)
        }

        // "Hay đi cùng": the amount of another item changed on this page, so the visitor stays on this page, at that list.
        // "on" is looked up, never used as an address, so only a real item's page can come out of it.
        if (from == ReturnTo.Item && !string.IsNullOrEmpty(on) && await catalog.FindAsync(on, cancellationToken) is not null)
        {
            return LocalRedirect(SiteLinks.Item(on) + Anchors.Link(Anchors.Together));
        }

        if (from == ReturnTo.Item && !string.IsNullOrEmpty(slug))
        {
            return LocalRedirect(SiteLinks.Item(slug) + Anchors.Link(Anchors.ItemBuy));
        }

        // − + and remove on the review page or in the cart (F35, F37). The review page comes back at the same line, or at
        // the list when the line went (0 or less takes it out). An emptied box shows that page's or the cart's empty state.
        if (from == ReturnTo.Review)
        {
            var at = quantity > 0 && !string.IsNullOrEmpty(slug) ? Anchors.ItemCard(slug) : Anchors.ReviewLines;
            return LocalRedirect(SiteLinks.ReviewPath + Anchors.Link(at));
        }

        if (from == ReturnTo.Cart)
        {
            return LocalRedirect(SiteLinks.Cart.Href);
        }

        if (from == ReturnTo.SoldOut)
        {
            return LocalRedirect(SiteLinks.SoldOutPath);
        }

        // Back to the same list, the same filters and as many cards (n), at the card that changed.
        var anchor = Anchors.Link(string.IsNullOrEmpty(slug) ? Anchors.Items : Anchors.ItemCard(slug));
        return LocalRedirect(ItemListQuery.Sent(category, q, sort, inDate, fit, price, brand, origin, n).Href(anchor));
    }

    // "Chọn món cho hộp quà" ends here (the quick amounts only fill the field). A wrong value saves nothing: the page
    // comes back with a red message under the field and what the visitor typed. A good one is saved and the visitor goes
    // on to step 2 (post, then redirect). The date comes as day/month/year (a day chip or the calendar fills the box
    // the same way). An empty date is not one yet: the same message as a wrong one.
    [HttpPost(SiteLinks.BuilderPath)]
    public async Task<IActionResult> Budget(BuilderForm form, CancellationToken cancellationToken)
    {
        var budgetProblem = limits.ParseBudget(form.Budget, out var budget);
        var dateText = (form.DeliveryDate ?? "").Trim();
        var dateProblem = limits.ParseDate(dateText, out var date);

        if (budgetProblem != BudgetProblem.None || dateProblem != DateProblem.None)
        {
            return View("Budget", await BudgetPageAsync(new BudgetPage
            {
                BudgetText = budgetProblem == BudgetProblem.None ? Vnd.Format(budget) : form.Budget ?? "",
                DateText = date is { } ok ? VnDate.Day(ok) : dateText,
                BudgetProblem = budgetProblem,
                DateProblem = dateProblem,
                ReturnToItem = await ReturnItemAsync(form.From, form.On, cancellationToken),
            }, cancellationToken));
        }

        if (await hampers.FindAsync(HamperCookie.Read(Request), cancellationToken) is null && !rateLimits.TryNewHamper(HttpContext))
        {
            return this.TooManyNewHampers();
        }

        var hamper = await hampers.SaveAsync(HamperCookie.Read(Request), budget, date, cancellationToken);
        HamperCookie.Write(Response, hamper.Token);
        return await ReturnItemAsync(form.From, form.On, cancellationToken) is { } slug
            ? LocalRedirect(SiteLinks.Item(slug) + Anchors.Link(Anchors.ItemBuy))
            : LocalRedirect(SiteLinks.BuilderItemsPath);
    }
}
