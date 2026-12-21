using System.Globalization;
using Peekbox.Web.Content;
using Peekbox.Web.Formatting;

namespace Peekbox.Web.Services;

// The next day of an occasion, shown under the title of its page. "Today" is Vietnam's date (BuilderLimits.Today).
// Fixed days (Valentine, 8/3, 20/10, 20/11, Christmas) come round every year; Tết and Trung thu come from the typed lists
// in content/data/occasion-dates.json. When a list has run out, that page has no date line (a test warns a year before).
public sealed class OccasionDates(OccasionDatesContent content, BuilderLimits limits)
{
    public IReadOnlyList<OccasionDay> For(string occasionId)
    {
        var today = limits.Today;
        var days = new List<OccasionDay>();

        foreach (var fixedDay in content.EveryYear.Where(d => d.Occasion == occasionId))
        {
            var (month, day) = fixedDay.MonthAndDay;
            var date = new DateOnly(today.Year, month, day);
            days.Add(Make(fixedDay.Label, date >= today ? date : date.AddYears(1), today));
        }

        if (occasionId == OccasionDatesContent.TetId && content.Tet.Cast<DateOnly?>().FirstOrDefault(d => d >= today) is { } tet)
        {
            days.Add(Make(string.Format(CultureInfo.InvariantCulture, content.TetLabel, LunarYear.Name(tet.Year)), tet, today));
        }

        if (occasionId == OccasionDatesContent.TrungThuId && content.TrungThu.Cast<DateOnly?>().FirstOrDefault(d => d >= today) is { } midAutumn)
        {
            days.Add(Make(content.TrungThuLabel, midAutumn, today));
        }

        return days.OrderBy(d => d.Date).ToList();
    }

    private OccasionDay Make(string label, DateOnly date, DateOnly today)
    {
        var left = date.DayNumber - today.DayNumber;
        return new OccasionDay(label, date, left, left == 0 ? content.Today : string.Format(CultureInfo.InvariantCulture, content.Left, left));
    }
}

// Label "Tết Đinh Mùi", the Date, the days left and the text for them ("Còn 53 ngày", or "Hôm nay" on the day).
public sealed record OccasionDay(string Label, DateOnly Date, int DaysLeft, string Left);
