using System.Text;
using Peekbox.Web.Data;

namespace Peekbox.Web.Services;

// An order's delivery as a calendar file (iCalendar, RFC 5545), so a visitor can put the day in their own calendar: one event on the
// delivery day for the delivery window. Times are written in UTC, so the file needs no time zone definition (Vietnam is UTC+7 all
// year). The event's UID is the order number, so opening the file again replaces the event instead of adding a second one.
// What it holds is what the visitor already sees on the order page, and it leaves their device only if they send it.
public static class DeliveryCalendar
{
    private static readonly TimeSpan Vietnam = TimeSpan.FromHours(7);

    // Whether the order still has a delivery to remember: not a cancelled one, and not one already delivered.
    public static bool Applies(Order order) => order.Status is not (OrderStatus.Cancelled or OrderStatus.Delivered);

    public static string FileName(Order order) => $"peekbox-{order.Number}.ics";

    public static string Build(Order order, DateTimeOffset now)
    {
        var (from, to) = DeliveryWindows.Hours(order.DeliveryWindow);
        var lines = new List<string>
        {
            "BEGIN:VCALENDAR",
            "VERSION:2.0",
            "PRODID:-//Peekbox//Giao hang//VI",
            "CALSCALE:GREGORIAN",
            "METHOD:PUBLISH",
            "BEGIN:VEVENT",
            $"UID:{order.Number}@peekbox",
            $"DTSTAMP:{Utc(now)}",
            $"DTSTART:{Utc(Local(order.DeliveryDate, from))}",
            $"DTEND:{Utc(Local(order.DeliveryDate, to))}",
            $"SUMMARY:{Escape($"Peekbox giao hộp quà {order.Number}")}",
            $"LOCATION:{Escape($"{order.Street}, {order.WardName}")}",
            $"DESCRIPTION:{Escape($"Giao cho {order.RecipientName}, {DeliveryWindows.Label(order.DeliveryWindow)}.\nMã đơn hàng: {order.Number}.")}",
            "TRANSP:TRANSPARENT",
            "END:VEVENT",
            "END:VCALENDAR",
        };
        return string.Concat(lines.Select(l => Fold(l) + "\r\n"));
    }

    private static DateTimeOffset Local(DateOnly day, TimeOnly time) => new(day.ToDateTime(time), Vietnam);

    private static string Utc(DateTimeOffset moment) => moment.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", System.Globalization.CultureInfo.InvariantCulture);

    // TEXT values: backslash, semicolon, comma and a new line are written with a backslash.
    public static string Escape(string text) => text
        .Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace(";", "\\;", StringComparison.Ordinal)
        .Replace(",", "\\,", StringComparison.Ordinal)
        .Replace("\r\n", "\\n", StringComparison.Ordinal)
        .Replace("\n", "\\n", StringComparison.Ordinal);

    // A line is at most 75 octets: longer ones continue on the next line after a space. A character is never cut in the middle.
    public static string Fold(string line)
    {
        var result = new StringBuilder();
        var octets = 0;
        foreach (var rune in line.EnumerateRunes())
        {
            var size = rune.Utf8SequenceLength;
            if (octets + size > 75)
            {
                result.Append("\r\n ");
                octets = 1;
            }

            result.Append(rune.ToString());
            octets += size;
        }

        return result.ToString();
    }
}
