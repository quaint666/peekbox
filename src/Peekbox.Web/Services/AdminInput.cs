using System.Globalization;

namespace Peekbox.Web.Services;

// How the admin forms read what was typed (shared by the items, coupons, settings and users screens): a whole number with
// optional thousands marks, a date as <input type="date"> sends it, a required text with a length limit. A bad box becomes a
// message in the list of problems, never an exception.
internal static class AdminInput
{
    public static string Thousands(long value) => value.ToString("N0", CultureInfo.InvariantCulture).Replace(',', '.');

    // Plain digits, or digits in groups of three split by dots, commas or spaces ("250.000", "1 000 000"). A mark anywhere else is a typo,
    // not a thousands mark: "1.5" and "55.0" would otherwise become 15 and 550 without a word (the same rule as the builder's budget box).
    private static readonly System.Text.RegularExpressions.Regex Grouped = new(@"^[0-9]{1,3}([., \u00A0][0-9]{3})+$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    public static long? Number(string? text, long min, long max)
    {
        var typed = (text ?? "").Trim();
        if (typed.Length is 0 or > 20 || !(typed.All(char.IsAsciiDigit) || Grouped.IsMatch(typed)))
        {
            return null;
        }

        var digits = new string(typed.Where(char.IsAsciiDigit).ToArray());
        if (digits.Length > 12 || !long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var value))
        {
            return null;
        }

        return value >= min && value <= max ? value : null;
    }

    // Empty is fine (null, no problem); a text that is not a date adds the problem.
    public static DateOnly? Date(string? text, string label, List<string> problems)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        if (DateOnly.TryParseExact(text.Trim(), BuilderLimits.DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return date;
        }

        problems.Add($"{label} phải là một ngày hợp lệ, hoặc để trống.");
        return null;
    }

    public static string Required(string? text, int max, string label, List<string> problems)
    {
        var value = text?.Trim() ?? "";
        if (value.Length == 0)
        {
            problems.Add($"{label} không được để trống.");
        }
        else if (value.Length > max)
        {
            problems.Add($"{label} tối đa {max} ký tự.");
        }

        return value;
    }
}
