using System.Globalization;

namespace Peekbox.Web.Formatting;

// Dates as Vietnamese readers write them. One place, so every page writes them the same way.
public static class VnDate
{
    // 15/01/2027
    // The clock time in Vietnam (a fixed +7, there is no daylight saving), as "14:32".
    public static string Clock(DateTimeOffset moment) => moment.ToOffset(TimeSpan.FromHours(7)).ToString("HH:mm", CultureInfo.InvariantCulture);

    // 15/01/2027 14:32 in Vietnam time.
    public static string Stamp(DateTimeOffset moment) => moment.ToOffset(TimeSpan.FromHours(7)).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);

    public static string Day(DateOnly date) => date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    // "T2" to "T7" and "CN": the short weekday on a day chip.
    public static string Weekday(DateOnly date) => date.DayOfWeek == DayOfWeek.Sunday ? "CN" : $"T{(int)date.DayOfWeek + 1}";

    private static readonly string[] LongWeekdays = ["Chủ Nhật", "thứ Hai", "thứ Ba", "thứ Tư", "thứ Năm", "thứ Sáu", "thứ Bảy"];

    // "thứ Hai" to "thứ Bảy" and "Chủ Nhật": the weekday written out.
    public static string LongWeekday(DateOnly date) => LongWeekdays[(int)date.DayOfWeek];

    // "thứ Bảy 06/02/2027"
    public static string DayWithWeekday(DateOnly date) => LongWeekday(date) + " " + Day(date);

    // 12/2027: the short expiry on an item card that is in date
    public static string Month(DateOnly date) => date.ToString("MM/yyyy", CultureInfo.InvariantCulture);

    // What an item with no expiry date (not food) shows wherever an expiry date would be.
    public const string NoExpiry = "Không có hạn dùng";

    // "HSD 12/2027", or NoExpiry: the short expiry in a line of item facts.
    public static string Expiry(DateOnly? date) => date is { } d ? "HSD " + Month(d) : NoExpiry;
}
