using System.Text;

namespace Peekbox.Web.Services;

// The CSV of the items screen (wave 4a), written and read by hand (no package): RFC 4180 with a comma, quotes doubled, a line break
// allowed inside quotes, a UTF-8 byte order mark ignored on reading and written on export (Excel needs it for Vietnamese letters).
public static class ItemCsv
{
    public const int MaxRows = 500;

    public const int MaxBytes = 200_000;

    public const int MaxFields = 12;

    public const int MaxFieldLength = 500;

    public static readonly string[] Header = ["slug", "name", "price", "stock", "expiry"];

    // A cell for a spreadsheet: quoted when it needs it, and a leading = + - @ tab or CR is neutralised with a quote mark in front, or a
    // spreadsheet would run it as a formula (the same guard as Bloomy's export). Numbers and dates are written plainly, never guarded.
    public static string Cell(string? value, bool text = true)
    {
        value ??= "";
        if (text && value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
        {
            value = "'" + value;
        }

        return value.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
    }

    public static string Line(params string[] cells) => string.Join(",", cells) + "\r\n";

    // The records of the text, or why it cannot be read. A record is its list of fields; the first is the header.
    public static (List<string[]> Records, string? Problem) Parse(string text)
    {
        var records = new List<string[]>();
        var fields = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;
        var justClosed = false;   // the field ended with a closing quote: only a comma or a line end may follow
        var index = text.Length > 0 && text[0] == '﻿' ? 1 : 0;

        string? Fail(string why) => why;

        for (; index < text.Length; index++)
        {
            var c = text[index];
            if (c == '\0')
            {
                return ([], "Tệp có ký tự không hợp lệ.");
            }

            if (inQuotes)
            {
                if (c == '"')
                {
                    if (index + 1 < text.Length && text[index + 1] == '"')
                    {
                        field.Append('"');
                        index++;
                    }
                    else
                    {
                        inQuotes = false;
                        justClosed = true;
                    }
                }
                else
                {
                    field.Append(c);
                }

                continue;
            }

            if (c == '"')
            {
                if (field.Length > 0 || justClosed)
                {
                    return ([], $"Dòng {records.Count + 1}: dấu ngoặc kép đặt sai chỗ.");
                }

                inQuotes = true;
            }
            else if (c == ',')
            {
                fields.Add(field.ToString());
                field.Clear();
                justClosed = false;
            }
            else if (c is '\r' or '\n')
            {
                if (c == '\r' && index + 1 < text.Length && text[index + 1] == '\n')
                {
                    index++;
                }

                fields.Add(field.ToString());
                field.Clear();
                justClosed = false;
                if (!(fields.Count == 1 && fields[0].Length == 0))
                {
                    records.Add([.. fields]);   // a blank line is skipped
                }

                fields.Clear();
            }
            else if (justClosed)
            {
                return ([], $"Dòng {records.Count + 1}: dấu ngoặc kép đặt sai chỗ.");
            }
            else
            {
                field.Append(c);
            }

            if (field.Length > MaxFieldLength || fields.Count > MaxFields)
            {
                return ([], $"Dòng {records.Count + 1}: ô quá dài hoặc quá nhiều cột.");
            }

            if (records.Count > MaxRows)
            {
                return ([], $"Tệp có quá {MaxRows} dòng.");
            }
        }

        if (inQuotes)
        {
            return ([], Fail("Tệp có dấu ngoặc kép chưa đóng."));
        }

        if (field.Length > 0 || fields.Count > 0 || justClosed)
        {
            fields.Add(field.ToString());
            records.Add([.. fields]);
        }

        return (records, null);
    }
}
