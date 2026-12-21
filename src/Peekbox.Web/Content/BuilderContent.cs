using System.Text.Json;

namespace Peekbox.Web.Content;

// The Vietnamese text of the box builder (/builder, /builder/chon-mon, /builder/review). It lives in
// content/data/builder.json (one copy); the project copies it next to the app as Content/builder.json, and it is read
// once, when the app starts. A key missing from the file stops the app. A "{0}" in a text is filled with an amount, a
// name, a date or a count.
public sealed record BuilderContent(
    IReadOnlyList<string> Steps,
    string StepsLabel,
    string StepDone,
    string StepTodo,
    BuilderBudgetText Budget,
    BuilderPackagingText Packaging,
    BuilderItemsText Items,
    BuilderBoxText Box,
    BuilderReviewText Review)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    public static string FilePath => Path.Combine(AppContext.BaseDirectory, "Content", "builder.json");

    public static BuilderContent Load(string path) =>
        Parse(File.ReadAllText(path)) ?? throw new InvalidOperationException($"{path} is empty.");

    // Throws JsonException if the JSON is broken or a key is missing.
    public static BuilderContent? Parse(string json) => JsonSerializer.Deserialize<BuilderContent>(json, JsonOptions);
}

// Step 1: the budget and the delivery date. WeekdaysShort heads the calendar's columns from Monday; Weekdays names a
// day from Sunday (as DayOfWeek counts).
public sealed record BuilderBudgetText(
    string Title, string Lead,
    string BudgetLabel, string BudgetNote, string BudgetError, string AmountsLabel,
    string DateLabel, string DatePlaceholder, string DateInvalid, string DateTooEarly, string DateTooLate,
    string DaysLabel, string OtherDay, string FullSuffix, string FullNote,
    string CalendarOpen, string CalendarLabel, string CalendarMonth, string CalendarPrevious, string CalendarNext,
    IReadOnlyList<string> WeekdaysShort, IReadOnlyList<string> Weekdays,
    string UsedNote, string Submit, string ReadyLink);

// The packaging choices (F33). OverBudget is under a choice whose fee does not fit in the budget, {0} how far over it
// would take the box (mockup app.js packs: "… vượt ngân sách X").
public sealed record BuilderPackagingText(string OverBudget);

// Step 2 (/builder/chon-mon, 2026-12-20 redesign): the head, the category tabs, the search, the sort, the filters, the
// count line and the item cards. Sorts follow ItemSort's order; Prices follow ItemFacets.PriceRanges.
public sealed record BuilderItemsText(
    string Title, string Facts, string ChangeLink, string ReadyLink,
    string CategoriesLabel, string AllCategories, string SearchLabel, string SearchPlaceholder, string SortLabel, IReadOnlyList<string> Sorts,
    string Price, string Brand, string Origin, IReadOnlyList<string> Prices, string Fit, string FitShort, string InDate,
    string Filters, string FiltersTitle, string FiltersUsed, string FilterReset, string FilterShow, string FilterApply, string FilterClose,
    string Count, string CountPaged, string Hidden, string ShowHidden, string RemoveFilter, string More,
    string NoMatch, string NoMatchSearch, string ClearFilters,
    string Add, string AddLabel, string Over, string Late, string SoldOut,
    string RowAll, string RowEnd, string RowInBox, string RowsHint, string UsedNote, string RowPrevious, string RowNext, string Expiry,
    string SuggestLabel, string SuggestItems, string SuggestCategories, string SuggestCount, string SuggestMore);

// "Hộp của bạn" on step 2, as a slip beside the items (computer) or a sheet from the bar at the bottom (phone).
public sealed record BuilderBoxText(
    string Title, string Count, string Clear, string Close, string Empty, string From,
    string PackagingLabel, string PackagingChange, string PackagingLocked, string PackagingFree, string PackagingSave, string PackagingNote,
    string Total, string Left, string Over, string Late, string LineLate, string Next, string NextEmpty,
    string BarLeft, string BarOver, string BarOpen, string BarLabel, string Undo);

// Step 3 (/builder/review, 2026-12-21 redesign): the two cards, the lines, the total and the empty box. The other words
// of the page are the ones step 2 already says (Box, Items, Budget).
public sealed record BuilderReviewText(
    string Title, string FactsTitle, string LinesTitle, string Back, string Each, string LineLate, string SlipTitle, string Tax,
    string DeliveryNote, string Add, string DropLate, string ChangeDate, string EmptyTitle, string EmptyText,
    string Minus, string Plus, string Remove, string AskTitle, string AskText, string AskYes, string AskNo, string BarLabel,
    string PackOver);
