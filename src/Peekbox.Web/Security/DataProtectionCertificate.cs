using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Peekbox.Web.Security;

// The certificate that encrypts the Data Protection keys stored in the database (Program.cs). Those keys make the admin's sign-in
// cookie, so without it a copy of the database (a dump) is enough to sign in as anyone. Two settings, a PKCS #12 file as base64 and
// its password; neither set leaves the keys unencrypted, and anything else that cannot work stops the start. The messages name the
// setting and never show its value.
public static class DataProtectionCertificate
{
    public const string PfxKey = "DataProtection:CertificatePfx";

    public const string PasswordKey = "DataProtection:CertificatePassword";

    public static X509Certificate2? FromConfiguration(IConfiguration configuration)
    {
        var pfx = configuration[PfxKey]?.Trim() ?? "";
        var password = configuration[PasswordKey] ?? "";
        if (pfx.Length == 0 && password.Length == 0)
        {
            return null;
        }

        if (pfx.Length == 0 || password.Length == 0)
        {
            throw new InvalidOperationException($"{PfxKey} and {PasswordKey} go together: only one of them is set.");
        }

        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(pfx);
        }
        catch (FormatException)
        {
            throw new InvalidOperationException($"{PfxKey} is not base64.");
        }

        X509Certificate2 certificate;
        try
        {
            certificate = X509CertificateLoader.LoadPkcs12(bytes, password);
        }
        catch (CryptographicException)
        {
            throw new InvalidOperationException($"{PfxKey} could not be opened: it is not a PKCS #12 file, or {PasswordKey} is wrong.");
        }

        using var key = certificate.GetRSAPrivateKey();
        if (key is null)
        {
            certificate.Dispose();
            throw new InvalidOperationException($"{PfxKey} holds no RSA private key, so what it encrypts could not be read again.");
        }

        return certificate;
    }

    // The line written to the log at start.
    public static string Describe(X509Certificate2? certificate) => certificate is null
        ? "Data Protection keys: stored unencrypted (no certificate set)."
        : $"Data Protection keys: encrypted with certificate {certificate.Thumbprint}.";
}
