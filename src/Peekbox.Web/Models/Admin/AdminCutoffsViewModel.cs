using Peekbox.Web.Navigation;
using Peekbox.Web.Services;

namespace Peekbox.Web.Models.Admin;

// The delivery limits screen. EditDate is the special day open in the form (from the address); Creating is an empty form.
// Typed is what a form shows when the last save was refused.
public sealed record AdminCutoffsViewModel(
    DeliveryRuleInfo Rule, IReadOnlyList<DeliveryDayRow> Days, DeliveryDayRow? Open, bool Creating, DateOnly Today, string? Notice, string? Error,
    IReadOnlyList<string> RuleProblems, IReadOnlyList<string> DayProblems, DeliveryRuleForm? TypedRule = null, DeliveryDayForm? TypedDay = null)
{
    public bool FormOpen => Creating || Open is not null;

    public string RuleValue(Func<DeliveryRuleForm, string?> typed, string stored) => TypedRule is { } form ? typed(form) ?? "" : stored;

    public string DayValue(Func<DeliveryDayForm, string?> typed, string stored) => TypedDay is { } form ? typed(form) ?? "" : stored;

    public string Link(DateOnly date) => SiteLinks.AdminCutoffsPath + "?day=" + date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
}
