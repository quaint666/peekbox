using System.Text.RegularExpressions;

namespace Peekbox.Web.Formatting;

// A text from the content files with "{0}", "{1}" in it, cut into its plain parts and its places, so a view can write the
// filled-in values in bold ("Ngân sách <strong>800.000đ</strong>, giao <strong>Thứ Hai 21/12</strong>") without Html.Raw.
public static partial class TextParts
{
    public sealed record Part(string Text, int? Slot);

    public static IReadOnlyList<Part> Of(string format) =>
        Slots().Split(format)
            .Select((piece, i) => i % 2 == 1 ? new Part("", int.Parse(piece, System.Globalization.CultureInfo.InvariantCulture)) : new Part(piece, null))
            .Where(p => p.Slot is not null || p.Text.Length > 0)
            .ToList();

    [GeneratedRegex(@"\{(\d)\}")]
    private static partial Regex Slots();
}
