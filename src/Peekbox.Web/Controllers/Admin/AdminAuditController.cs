using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Peekbox.Web.Models.Admin;
using Peekbox.Web.Navigation;
using Peekbox.Web.Security.Admin;
using Peekbox.Web.Services;

namespace Peekbox.Web.Controllers.Admin;

// The audit log (wave 4a): who changed what, newest first, 50 to a page, with a filter on the person and the kind of change.
// Owner only; it is read, never edited.
[Authorize(Policy = AdminPolicies.OwnerOnly)]
public class AdminAuditController(AdminAudit audit) : AdminControllerBase
{
    [HttpGet(SiteLinks.AdminAuditPath)]
    [HttpHead(SiteLinks.AdminAuditPath)]
    public async Task<IActionResult> Index(string? kind, string? user, string? page, CancellationToken cancellationToken)
    {
        var filter = new AdminAuditFilter(kind?.Trim(), user?.Trim());
        var result = await audit.ListAsync(filter, int.TryParse(page, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var number) ? number : 1, cancellationToken);
        return View(new AdminAuditViewModel(filter, result));
    }
}
