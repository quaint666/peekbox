using System.Globalization;
using System.Text.Json;

namespace Peekbox.Web.Content;

// The next day of each occasion (content/data/occasion-dates.json, read once at start; the project copies it next to
// the app as Content/occasion-dates.json). Tết and Trung thu follow the Vietnamese lunar calendar, so their dates are a
// typed list, each checked on a Vietnamese calendar: .NET's lunar calendar is China's and is a day off in some years.
// A wrong file stops the app, with a message that names the file and the bad value. A year missing at the END of a list
// is not an error here (that page just shows no date); a test fails a year before.
public sealed record OccasionDatesContent(
    string Left,
    string Today,
    string TetLabel,
    string TrungThuLabel,
    IReadOnlyList<EveryYearDay> EveryYear,
    IReadOnlyList<DateOnly> Tet,
    IReadOnlyList<DateOnly> TrungThu)
{
    // The six occasion pages (ids in content/data/hampers.json). The lunar ones are fixed in code.
    public const string TetId = "tet";
    public const string TrungThuId = "trung-thu";
    private static readonly string[] OccasionIds = [TetId, "valentine", "phu-nu", TrungThuId, "20-11", "giang-sinh"];

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        RespectNullableAnnotations = true,
        // Without this a key missing from the file is not an error: the text just becomes null.
        RespectRequiredConstructorParameters = true,
    };

    public static string FilePath => Path.Combine(AppContext.BaseDirectory, "Content", "occasion-dates.json");

    // The file as written: the lunar dates are still text, so a bad one can be named in the message.
    private sealed record Raw(
        string Left, string Today, string TetLabel, string TrungThuLabel,
        IReadOnlyList<EveryYearDay> EveryYear, IReadOnlyList<string> Tet, IReadOnlyList<string> TrungThu);

    public static OccasionDatesContent Load(string path)
    {
        try
        {
            var raw = JsonSerializer.Deserialize<Raw>(File.ReadAllText(path), JsonOptions)
                ?? throw new InvalidOperationException("the file is empty.");
            foreach (var day in raw.EveryYear)
            {
                CheckEveryYear(day);
            }

            return new OccasionDatesContent(
                raw.Left, raw.Today, raw.TetLabel, raw.TrungThuLabel, raw.EveryYear, ParseList("tet", raw.Tet), ParseList("trung_thu", raw.TrungThu));
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            throw new InvalidOperationException($"{path}: {e.Message}", e);
        }
    }

    private static void CheckEveryYear(EveryYearDay day)
    {
        if (!OccasionIds.Contains(day.Occasion) || day.Occasion is TetId or TrungThuId)
        {
            throw new InvalidOperationException($"\"{day.Occasion}\" is not an occasion with a fixed day every year.");
        }

        // 2027 is not a leap year, so 29/02 is refused too: the day must exist every year.
        if (!DateOnly.TryParseExact(day.Day + "/2027", "dd/MM/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
        {
            throw new InvalidOperationException($"\"{day.Day}\" is not a real day (write it as dd/MM).");
        }
    }

    private static List<DateOnly> ParseList(string name, IReadOnlyList<string> texts)
    {
        if (texts.Count == 0)
        {
            throw new InvalidOperationException($"the list \"{name}\" is empty.");
        }

        var dates = texts.Select(t => DateOnly.TryParseExact(t, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d
            : throw new InvalidOperationException($"\"{t}\" in the list \"{name}\" is not a real day (write it as yyyy-MM-dd).")).ToList();
        for (var i = 1; i < dates.Count; i++)
        {
            if (dates[i] <= dates[i - 1])
            {
                throw new InvalidOperationException($"the list \"{name}\" is not in rising order at {dates[i]:yyyy-MM-dd}.");
            }
        }

        return dates;
    }
}

// A day that falls on the same date every year: Day is "dd/MM".
public sealed record EveryYearDay(string Occasion, string Label, string Day)
{
    public (int Month, int DayOfMonth) MonthAndDay => (int.Parse(Day[3..], CultureInfo.InvariantCulture), int.Parse(Day[..2], CultureInfo.InvariantCulture));
}
