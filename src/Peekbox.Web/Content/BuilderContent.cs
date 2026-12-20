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
    BuilderBudgetText Budget,
    BuilderPackagingText Packaging)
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
