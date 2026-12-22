using Peekbox.Web.Services;

namespace Peekbox.Web.Models;

// Step 1 of the builder (/builder, 2026-12-19 redesign): the budget and the delivery date.
public sealed record BudgetPage
{
    // How many day chips the page shows, from the earliest day that can be delivered (the mockup: seven).
    public const int DayChips = 7;

    // What the two fields show: the saved values, an amount picked without scripts, what the visitor typed when
    // something was wrong, or nothing. The date is day/month/year, as it is typed.
    public string BudgetText { get; init; } = "";

    public string DateText { get; init; } = "";

    // The slug of the item page the visitor came from (a real item, checked), kept in the form as hidden fields; null otherwise.
    public string? ReturnToItem { get; init; }

    public BudgetProblem BudgetProblem { get; init; }

    public DateProblem DateProblem { get; init; }

    // The amount in the field and the day in the date box, when they can be read: they mark their chip (a day that is
    // no chip, or a date with a problem, marks "Ngày khác").
    public long? ShownBudgetVnd { get; init; }

    public DateOnly? ShownDate { get; init; }

    // The next days from the earliest one, each free or "Kín".
    public IReadOnlyList<DayChoice> Days { get; init; } = [];

    // Today in Vietnam (a day of this year is written without its year), and the calendar's first and last day that can be picked.
    public DateOnly Today { get; init; }

    public DateOnly Earliest { get; init; }

    public DateOnly Latest { get; init; }

    // Set once, after "Chọn hộp này" with no delivery date saved yet: says what was put in the box.
    public UsedHamper? UsedHamper { get; init; }

    // The occasion whose page "Hoặc chọn một hộp có sẵn" opens: the season banner's, else home.json's season_occasion.
    public string ReadyOccasion { get; init; } = "";
}
