using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Peekbox.Web.Models.Admin;
using Peekbox.Web.Navigation;
using Peekbox.Web.Security.Admin;
using Peekbox.Web.Services;

namespace Peekbox.Web.Controllers.Admin;

// The stats (wave 4c; mockup 09): Manager and Owner. The range is 7, 30 (default) or 90 days ending today; any other value is 30.
[Authorize(Policy = AdminPolicies.ManagerUp)]
public class AdminStatsController(AdminStats stats) : AdminControllerBase
{
    [HttpGet(SiteLinks.AdminStatsPath)]
    [HttpHead(SiteLinks.AdminStatsPath)]
    public async Task<IActionResult> Index(string? range, CancellationToken cancellationToken) =>
        View(new AdminStatsViewModel(await stats.ReportAsync(AdminStats.RangeOf(range), cancellationToken)));
}
