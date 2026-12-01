using System.Security.Cryptography;
using System.Text;

namespace Peekbox.Web.Security.Admin;

// The one-time code of an authenticator app (RFC 6238: HMAC-SHA1, 30-second steps, 6 digits), written here from the RFC so that no package is
// needed. Verify accepts the step before, the step now and the step after (a phone clock a little off), and tells which step matched, so
// that a code already used can be refused (AdminTotp keeps the last step used).
public static class Totp
{
    public const int Digits = 6;

    public const int StepSeconds = 30;

    public static byte[] NewSecret() => RandomNumberGenerator.GetBytes(20);

    public static long StepOf(DateTimeOffset moment) => moment.ToUnixTimeSeconds() / StepSeconds;

    public static string Code(byte[] secret, long step)
    {
        Span<byte> counter = stackalloc byte[8];
        System.Buffers.Binary.BinaryPrimitives.WriteInt64BigEndian(counter, step);
        var hash = HMACSHA1.HashData(secret, counter);
        var offset = hash[^1] & 0x0F;
        var binary = ((hash[offset] & 0x7F) << 24) | (hash[offset + 1] << 16) | (hash[offset + 2] << 8) | hash[offset + 3];
        return (binary % 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
    }

    // The step whose code is the typed one, or null. All three steps are always compared, in constant time, so the answer does not
    // take longer for a closer guess. Spaces in the typed code are fine ("123 456").
    public static long? Match(byte[] secret, string? typed, DateTimeOffset now)
    {
        var digits = new string((typed ?? "").Where(c => c is not (' ' or '-')).ToArray());
        if (digits.Length != Digits || !digits.All(char.IsAsciiDigit))
        {
            return null;
        }

        long? found = null;
        var typedBytes = Encoding.ASCII.GetBytes(digits);
        for (var step = StepOf(now) - 1; step <= StepOf(now) + 1; step++)
        {
            if (CryptographicOperations.FixedTimeEquals(typedBytes, Encoding.ASCII.GetBytes(Code(secret, step))))
            {
                found = step;
            }
        }

        return found;
    }

    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    // RFC 4648 base32 without padding, in groups of four for reading: "ABCD EFGH ...".
    public static string Base32(byte[] data, bool grouped = true)
    {
        var text = new StringBuilder();
        int buffer = 0, bits = 0;
        foreach (var b in data)
        {
            buffer = (buffer << 8) | b;
            bits += 8;
            while (bits >= 5)
            {
                text.Append(Alphabet[(buffer >> (bits - 5)) & 31]);
                bits -= 5;
            }
        }

        if (bits > 0)
        {
            text.Append(Alphabet[(buffer << (5 - bits)) & 31]);
        }

        var plain = text.ToString();
        return grouped ? string.Join(' ', Enumerable.Range(0, (plain.Length + 3) / 4).Select(i => plain.Substring(i * 4, Math.Min(4, plain.Length - i * 4)))) : plain;
    }

    // The address an authenticator app reads (a QR code carries the same text; here the person types the key instead).
    public static string Uri(string issuer, string account, byte[] secret) =>
        $"otpauth://totp/{System.Uri.EscapeDataString(issuer)}:{System.Uri.EscapeDataString(account)}?secret={Base32(secret, grouped: false)}&issuer={System.Uri.EscapeDataString(issuer)}&digits={Digits}&period={StepSeconds}";
}
