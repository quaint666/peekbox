using Peekbox.Web.Services;

namespace Peekbox.Web.Models;

public sealed record BuilderViewModel
{
    // What the two fields show: the saved values, or what the visitor typed when something was wrong.
    public string BudgetText { get; init; } = "";

    public string DeliveryDateText { get; init; } = "";

    public BudgetProblem BudgetProblem { get; init; }

    public DateProblem DateProblem { get; init; }

    // The budget in use (saved), and an amount picked from "Chọn nhanh" that is in the field but not saved: then the
    // amber note says so (state 36). Picking never saves (decision 2026-11-17).
    public long? SavedBudgetVnd { get; init; }

    public long? PickedBudgetVnd { get; init; }

    // "Hộp gợi ý" (F15): ready hampers for the saved budget; null while the items are locked or under the lowest budget.
    public Suggestions? Suggestions { get; init; }

    // The next days from the earliest one, each free or "Kín" (wave 5); empty when the page is shown after a post with errors.
    public IReadOnlyList<DayChoice> Days { get; init; } = [];

    // "Bạn tặng ai?" (wave 5): the groups as tiles, the one chosen (?cho=) and its hampers.
    public WhoForPick? WhoFor { get; init; }

    // Set once, on the page the visitor lands on after "Dùng hộp này": says what was put in the box.
    public UsedHamper? UsedHamper { get; init; }

    // The saved delivery date, shown next to the checkbox. Null until a budget and a date are saved: the items stay locked.
    public DateOnly? SavedDeliveryDate { get; init; }

    // The item list and the filters it was made with; null while the items are locked.
    public ItemList? Items { get; init; }

    // What is in the hamper, with its quote; null while the items are locked.
    public Box? Box { get; init; }

    // The packaging choices of step 3; empty while the step is locked (no item in the box yet).
    public IReadOnlyList<PackagingOption> Packagings { get; init; } = [];
}

// The builder's "Hộp gợi ý": the occasions as chips (Chosen is filled in its colour), and the hampers of that occasion
// at the highest budget that fits the saved one ("Hộp đến 500.000đ").
// The ready hamper the visitor just used: its name and how many items (quantities added up) went into the box.
public sealed record UsedHamper(string Name, int Count);

public sealed record Suggestions(IReadOnlyList<OccasionLink> Occasions, OccasionLink Chosen, long BudgetVnd, IReadOnlyList<ReadyHamperCard> Hampers);

// The tiles of "Bạn tặng ai?": Chosen is the group the visitor tapped (null before), Hampers its ready hampers, cheapest first, each with the accent of
// its first occasion.
public sealed record WhoForPick(IReadOnlyList<WhoForGroup> Groups, WhoForGroup? Chosen, IReadOnlyList<ReadyHamperCard> Hampers, IReadOnlyDictionary<string, string> Accents);

// One card of the builder's strip of ready hampers, in "Hộp gợi ý" and in "Bạn tặng ai?": the hamper, the colour of its occasion, the box the
// visitor has (for "Thay hộp?") and which strip it is in (so the two never share an id).
public sealed record SuggestCard(ReadyHamperCard Card, string Accent, Box? Box, string Place);
