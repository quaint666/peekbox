using System.Globalization;
using Peekbox.Web.Content;

namespace Peekbox.Web.Formatting;

// The builder's words for a delivery day, written once for steps 1, 2 and 3: "Thứ Bảy 26/12"; a day of another year
// keeps its year. The weekday names come from builder.json.
public static class BuilderDay
{
    public static string Name(BuilderContent text, DateOnly day, DateOnly today) =>
        $"{text.Budget.Weekdays[(int)day.DayOfWeek]} {(day.Year == today.Year ? day.ToString("dd/MM", CultureInfo.InvariantCulture) : VnDate.Day(day))}";
}
