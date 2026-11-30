using System.Security.Cryptography;
using System.Text;

namespace Peekbox.Web.Security.Admin;

// Admin:TotpKey (environment Admin__TotpKey): 32 random bytes in base64. It encrypts the authenticator secrets in the database, so a copy of
// the database alone does not give anyone the codes. Without it the 2-step code cannot be turned on (and a person who had it on cannot sign
// in until the key is back: a missing key never lets anyone past the second step). A wrong value stops the site at start; the message
// names the setting, never the value. Make one with: openssl rand -base64 32
public sealed class TotpSettings
{
    private readonly byte[]? _key;

    private TotpSettings(byte[]? key) => _key = key;

    public bool Available => _key is not null;

    public static TotpSettings Off { get; } = new(null);

    public static TotpSettings With(byte[] key) => key.Length == 32 ? new(key) : throw new ArgumentException("The key must be 32 bytes.", nameof(key));

    public static TotpSettings FromConfiguration(IConfiguration configuration)
    {
        var text = configuration["Admin:TotpKey"]?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return Off;
        }

        try
        {
            var key = Convert.FromBase64String(text);
            return key.Length == 32 ? new(key) : throw new FormatException();
        }
        catch (FormatException)
        {
            throw new InvalidOperationException("Admin:TotpKey must be 32 random bytes written in base64 (the value is not shown).");
        }
    }

    // base64( nonce 12 | tag 16 | ciphertext ), bound to the person: a secret copied to another account's row does not decrypt.
    public string Encrypt(byte[] secret, int userId)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var cipher = new byte[secret.Length];
        var tag = new byte[16];
        using var aes = new AesGcm(_key ?? throw new InvalidOperationException("No key."), 16);
        aes.Encrypt(nonce, secret, cipher, tag, Aad(userId));
        return Convert.ToBase64String([.. nonce, .. tag, .. cipher]);
    }

    public byte[]? Decrypt(string? stored, int userId)
    {
        if (_key is null || string.IsNullOrEmpty(stored))
        {
            return null;
        }

        try
        {
            var all = Convert.FromBase64String(stored);
            if (all.Length < 29)
            {
                return null;
            }

            var plain = new byte[all.Length - 28];
            using var aes = new AesGcm(_key, 16);
            aes.Decrypt(all.AsSpan(0, 12), all.AsSpan(28), all.AsSpan(12, 16), plain, Aad(userId));
            return plain;
        }
        catch (Exception e) when (e is CryptographicException or FormatException)
        {
            return null;
        }
    }

    private static byte[] Aad(int userId) => Encoding.UTF8.GetBytes("peekbox-totp-v1:" + userId);
}
