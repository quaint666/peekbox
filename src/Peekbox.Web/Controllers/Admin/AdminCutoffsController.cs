using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Peekbox.Web.Models.Admin;
using Peekbox.Web.Navigation;
using Peekbox.Web.Security.Admin;
using Peekbox.Web.Services;

namespace Peekbox.Web.Controllers.Admin;

// The delivery limits (wave 4a; mockup 06): the general rule and the days with their own rule. Manager and Owner. The orders each
// window takes stays in Settings (the owner's number 30); a day can also be closed or limited to a number of orders for the whole day.
[Authorize(Policy = AdminPolicies.ManagerUp)]
public class AdminCutoffsController(AdminDeliveryRules rules, BuilderLimits limits) : AdminControllerBase
{
    private const string NoticeKey = "adminCutoffsNotice";
    private const string ErrorKey = "adminCutoffsError";

    [HttpGet(SiteLinks.AdminCutoffsPath)]
    [HttpHead(SiteLinks.AdminCutoffsPath)]
    public async Task<IActionResult> Index(string? day, bool? create, CancellationToken cancellationToken) =>
        await ShowAsync(day, create == true, null, null, [], [], cancellationToken);

    [HttpPost(SiteLinks.AdminCutoffsPath + "/rule")]
    public async Task<IActionResult> SaveRule(string? minDaysAhead, string? cutoff, CancellationToken cancellationToken)
    {
        var form = new DeliveryRuleForm(minDaysAhead, cutoff);
        var result = await rules.SaveRuleAsync(form, cancellationToken);
        if (!result.Saved)
        {
            return await ShowAsync(null, false, form, null, result.Problems, [], cancellationToken);
        }

        await AuditAsync(AuditActions.RulesSave, "delivery-rule", result.Summary);
        TempData[NoticeKey] = "Đã lưu quy tắc chung. Khách thấy ngày giao sớm nhất mới ngay.";
        return LocalRedirect(SiteLinks.AdminCutoffsPath);
    }

    [HttpPost(SiteLinks.AdminCutoffsPath + "/day")]
    public async Task<IActionResult> SaveDay(string? date, string? kind, string? limit, string? note, CancellationToken cancellationToken)
    {
        var form = new DeliveryDayForm(date, kind, limit, note);
        var result = await rules.SaveDayAsync(form, cancellationToken);
        if (!result.Saved)
        {
            return await ShowAsync(date, string.IsNullOrWhiteSpace(date), null, form, [], result.Problems, cancellationToken);
        }

        await AuditAsync(AuditActions.DaySave, "day:" + date?.Trim(), result.Summary);
        TempData[NoticeKey] = result.OrdersOnDay > 0 && kind?.Trim().ToLowerInvariant() != "open"
            ? $"Đã lưu ngày đặc biệt. Ngày này đã có {result.OrdersOnDay} đơn, các đơn đó vẫn được giao."
            : "Đã lưu ngày đặc biệt.";
        return LocalRedirect(SiteLinks.AdminCutoffsPath + "?day=" + date?.Trim());
    }

    [HttpPost(SiteLinks.AdminCutoffsPath + "/day/delete")]
    public async Task<IActionResult> DeleteDay(string? date, CancellationToken cancellationToken)
    {
        if (await rules.DeleteDayAsync(date, cancellationToken))
        {
            await AuditAsync(AuditActions.DayDelete, "day:" + date?.Trim(), "bỏ quy tắc riêng của ngày");
            TempData[NoticeKey] = "Đã bỏ quy tắc riêng của ngày này.";
        }
        else
        {
            TempData[ErrorKey] = "Không tìm thấy ngày đặc biệt này.";
        }

        return LocalRedirect(SiteLinks.AdminCutoffsPath);
    }

    private async Task<IActionResult> ShowAsync(
        string? day, bool creating, DeliveryRuleForm? typedRule, DeliveryDayForm? typedDay, IReadOnlyList<string> ruleProblems, IReadOnlyList<string> dayProblems,
        CancellationToken cancellationToken)
    {
        var days = await rules.DaysAsync(cancellationToken);
        var open = !creating && DateOnly.TryParseExact(day?.Trim(), BuilderLimits.DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? days.FirstOrDefault(d => d.Day.Date == date)
            : null;
        // A refused day that is not in the list yet (a new one) shows the empty form again, with what was typed.
        creating |= typedDay is not null && open is null;
        return View("Index", new AdminCutoffsViewModel(
            rules.Rule, days, open, creating, limits.Today, TempData[NoticeKey] as string, TempData[ErrorKey] as string, ruleProblems, dayProblems, typedRule, typedDay));
    }
}
