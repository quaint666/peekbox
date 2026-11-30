using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Peekbox.Web.Data;

namespace Peekbox.Web.Security.Admin;

public sealed record TotpSetup(string Blob, string Key, string Uri);

public enum TotpEnable { Enabled, BadCode, Expired, Unavailable, AlreadyOn }

public sealed record TotpEnableResult(TotpEnable Outcome, IReadOnlyList<string> RecoveryCodes);

// The pending sign-in: the password was right and the code is still to come. Held in a protected, time-limited box in the form, tied to the
// person's security stamp (a new password ends it) and carrying the page to go to.
internal sealed record PendingSignIn(int UserId, string Stamp, string Back);

// The 2-step code of the admin (wave 4c; Owner only; optional until set up, then asked at every sign-in). Every secret is encrypted with
// Admin:TotpKey; a code is accepted once (the last step used is kept, and written by a conditional UPDATE, so the same code sent twice at the same
// moment passes once); recovery codes are 10, shown once, kept only as hashes, and each works once.
public sealed class AdminTotp(PeekboxDbContext db, TotpSettings settings, IDataProtectionProvider protection, TimeProvider clock)
{
    public const int RecoveryCodes = 10;

    public const string Issuer = "Peekbox";

    public static readonly TimeSpan SetupLifetime = TimeSpan.FromMinutes(15);

    public static readonly TimeSpan PendingLifetime = TimeSpan.FromMinutes(5);

    private readonly ITimeLimitedDataProtector _setup = protection.CreateProtector("Peekbox.AdminTotp.Setup.v1").ToTimeLimitedDataProtector();
    private readonly ITimeLimitedDataProtector _pending = protection.CreateProtector("Peekbox.AdminTotp.Pending.v1").ToTimeLimitedDataProtector();

    public bool Available => settings.Available;

    // ---- turning it on ----

    // A new secret, shown to the person as text (the key and the address of an authenticator app). Nothing is stored yet: the secret waits in a
    // protected box (15 minutes) that comes back with the first code, which proves the app has it.
    public TotpSetup Begin(int userId, string userName)
    {
        var secret = Totp.NewSecret();
        var blob = _setup.Protect(JsonSerializer.Serialize(new SetupBox(userId, Convert.ToBase64String(secret))), SetupLifetime);
        return new TotpSetup(blob, Totp.Base32(secret), Totp.Uri(Issuer, userName, secret));
    }

    private sealed record SetupBox(int UserId, string Secret);

    // The page again, with the same key, from the box that came back with a wrong code; null when the box is not this person's or is too old.
    public TotpSetup? Restore(int userId, string userName, string? blob)
    {
        try
        {
            if (blob is not null && JsonSerializer.Deserialize<SetupBox>(_setup.Unprotect(blob)) is { } box && box.UserId == userId)
            {
                var secret = Convert.FromBase64String(box.Secret);
                return new TotpSetup(blob, Totp.Base32(secret), Totp.Uri(Issuer, userName, secret));
            }
        }
        catch (Exception e) when (e is CryptographicException or JsonException or FormatException)
        {
            // an old or foreign box: the caller starts again
        }

        return null;
    }

    public async Task<TotpEnableResult> EnableAsync(int userId, string? blob, string? code, CancellationToken cancellationToken = default)
    {
        if (!Available)
        {
            return new TotpEnableResult(TotpEnable.Unavailable, []);
        }

        SetupBox? box;
        try
        {
            box = blob is null ? null : JsonSerializer.Deserialize<SetupBox>(_setup.Unprotect(blob));
        }
        catch (Exception e) when (e is CryptographicException or JsonException)
        {
            box = null;
        }

        if (box is null || box.UserId != userId)
        {
            return new TotpEnableResult(TotpEnable.Expired, []);
        }

        var secret = Convert.FromBase64String(box.Secret);
        if (Totp.Match(secret, code, clock.GetUtcNow()) is not { } step)
        {
            return new TotpEnableResult(TotpEnable.BadCode, []);
        }

        var codes = Enumerable.Range(0, RecoveryCodes).Select(_ => NewRecoveryCode()).ToList();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        // Only a person who has it off may turn it on: two tabs finishing the same setup cannot both write a secret.
        var stored = settings.Encrypt(secret, userId);
        var now = clock.GetUtcNow();
        var rows = await db.Users.Where(u => u.Id == userId && u.TotpEnabledAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.TotpSecret, stored).SetProperty(u => u.TotpEnabledAt, now).SetProperty(u => u.TotpLastStep, step), cancellationToken);
        if (rows == 0)
        {
            return new TotpEnableResult(TotpEnable.AlreadyOn, []);
        }

        await db.AdminRecoveryCodes.Where(c => c.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        db.AdminRecoveryCodes.AddRange(codes.Select(c => new AdminRecoveryCode { UserId = userId, CodeHash = Hash(c) }));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new TotpEnableResult(TotpEnable.Enabled, codes.Select(Show).ToList());
    }

    // ---- turning it off ----

    public async Task<bool> DisableAsync(int userId, CancellationToken cancellationToken = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var rows = await db.Users.Where(u => u.Id == userId && u.TotpEnabledAt != null)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.TotpSecret, (string?)null).SetProperty(u => u.TotpEnabledAt, (DateTimeOffset?)null).SetProperty(u => u.TotpLastStep, 0L), cancellationToken);
        await db.AdminRecoveryCodes.Where(c => c.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return rows == 1;
    }

    // ---- the second step of a sign-in ----

    public string IssuePending(AdminUser user, string back) =>
        _pending.Protect(JsonSerializer.Serialize(new PendingSignIn(user.Id, user.SecurityStamp ?? "", back)), PendingLifetime);

    // Who the pending box is for, and where to go after; null when it is not ours, too old, or the person's stamp has changed since.
    public async Task<(AdminUser User, string Back)?> ReadPendingAsync(string? blob, CancellationToken cancellationToken = default)
    {
        PendingSignIn? pending;
        try
        {
            pending = blob is null ? null : JsonSerializer.Deserialize<PendingSignIn>(_pending.Unprotect(blob));
        }
        catch (Exception e) when (e is CryptographicException or JsonException)
        {
            return null;
        }

        if (pending is null)
        {
            return null;
        }

        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == pending.UserId, cancellationToken);
        return user is null || !user.IsActive || user.TotpEnabledAt is null || user.SecurityStamp != pending.Stamp ? null : (user, pending.Back);
    }

    // A 6-digit code from the app, or a recovery code. True when it was accepted (and so used up).
    public async Task<bool> VerifyAsync(AdminUser user, string? typed, CancellationToken cancellationToken = default)
    {
        if (!Available || user.TotpEnabledAt is null || string.IsNullOrWhiteSpace(typed))
        {
            return false;
        }

        var cleaned = new string(typed.Where(c => c is not (' ' or '-')).ToArray());
        if (cleaned.Length == 6 && cleaned.All(char.IsAsciiDigit))
        {
            var secret = settings.Decrypt(user.TotpSecret, user.Id);
            if (secret is null || Totp.Match(secret, cleaned, clock.GetUtcNow()) is not { } step)
            {
                return false;
            }

            // The step must be newer than the last one used; one UPDATE, so two copies of the same code at the same moment pass once.
            var id = user.Id;
            return await db.Users.Where(u => u.Id == id && u.TotpLastStep < step).ExecuteUpdateAsync(s => s.SetProperty(u => u.TotpLastStep, step), cancellationToken) == 1;
        }

        var hash = Hash(cleaned);
        var now = clock.GetUtcNow();
        var userId = user.Id;
        return await db.AdminRecoveryCodes.Where(c => c.UserId == userId && c.CodeHash == hash && c.UsedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.UsedAt, now), cancellationToken) == 1;
    }

    public Task<int> RecoveryLeftAsync(int userId, CancellationToken cancellationToken = default) =>
        db.AdminRecoveryCodes.CountAsync(c => c.UserId == userId && c.UsedAt == null, cancellationToken);

    // ---- recovery codes ----

    // 10 characters from an alphabet without look-alikes (50 bits), written "ABCDE-FGHJK".
    private const string CodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    private static string NewRecoveryCode() => new(RandomNumberGenerator.GetItems<char>(CodeAlphabet, 10));

    private static string Show(string code) => code[..5] + "-" + code[5..];

    // SHA-256 of the code in upper case without separators; the codes are random and long, so a fast hash is enough.
    public static string Hash(string code) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(new string(code.Where(c => c is not (' ' or '-')).ToArray()).ToUpperInvariant())));
}
