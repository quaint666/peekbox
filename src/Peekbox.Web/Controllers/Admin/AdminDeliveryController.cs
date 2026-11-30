using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Peekbox.Web.Models.Admin;
using Peekbox.Web.Navigation;
using Peekbox.Web.Services;

namespace Peekbox.Web.Controllers.Admin;

// The delivery sheet (wave 3): the day's orders by window, to print. Any staff member opens it (it has phones and addresses, as the
// orders screen does). The day is in the address; none or a text that is not a date is today.
public class AdminDeliveryController(DeliverySheet sheet, BuilderLimits limits) : AdminControllerBase
{
    [HttpGet(SiteLinks.AdminDeliveryPath)]
    [HttpHead(SiteLinks.AdminDeliveryPath)]
    public async Task<IActionResult> Index(string? date, CancellationToken cancellationToken)
    {
        var day = DateOnly.TryParseExact(date?.Trim(), BuilderLimits.DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed) ? parsed : limits.Today;
        return View(new AdminDeliveryViewModel(day, await sheet.BuildAsync(day, cancellationToken), limits.Today));
    }
}
