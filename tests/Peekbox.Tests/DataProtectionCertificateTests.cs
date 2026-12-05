using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Peekbox.Web.Data;
using Peekbox.Web.Security;

namespace Peekbox.Tests;

// The Data Protection keys encrypted with a certificate (Security/DataProtectionCertificate.cs), so that a copy of the database
// alone cannot make a sign-in cookie. These tests share one database of their own and start it with no keys: the keys in it are what
// is looked at.
[Collection(DatabaseCollection.Name)]
public class DataProtectionCertificateTests(PeekboxFixture fixture)
{
    private const string Password = "not-a-real-password";

    private static string? _database;   // made once: dropping a database is slow on a busy machine

    private async Task<string> NoKeysAsync()
    {
        _database ??= await fixture.NewMigratedDatabaseAsync();
        await RemoveKeysAsync(_database);
        return _database;
    }

    private static PeekboxDbContext Db(string connection) => new(new DbContextOptionsBuilder<PeekboxDbContext>().UseNpgsql(connection).Options);

    private static async Task RemoveKeysAsync(string connection)
    {
        await using var db = Db(connection);
        await db.DataProtectionKeys.ExecuteDeleteAsync(TestContext.Current.CancellationToken);
    }

    private static string NewPfx(string password = Password, bool withPrivateKey = true)
    {
        using var rsa = RSA.Create(3072);
        var request = new CertificateRequest("CN=peekbox-test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var made = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
        if (withPrivateKey)
        {
            return Convert.ToBase64String(made.Export(X509ContentType.Pkcs12, password));
        }

        using var publicOnly = X509CertificateLoader.LoadCertificate(made.RawData);
        return Convert.ToBase64String(publicOnly.Export(X509ContentType.Pkcs12, password));
    }

    private WebApplicationFactory<Program> App(string connection, string? pfx = null, string? password = null) =>
        fixture.Factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Default", connection);
            builder.UseSetting(DataProtectionCertificate.PfxKey, pfx ?? "");
            builder.UseSetting(DataProtectionCertificate.PasswordKey, password ?? "");
        });

    private static async Task<List<string>> StoredKeysAsync(string connection)
    {
        await using var db = Db(connection);
        return await db.DataProtectionKeys.Where(k => k.Xml!.StartsWith("<key ")).Select(k => k.Xml!).ToListAsync();
    }

    private static bool IsEncrypted(string xml) => xml.Contains("<encryptedSecret") && !xml.Contains("<masterKey");

    // A form filled in on one start of the app and sent to another: accepted only when the second can read the first's key.
    private async Task<(string Token, string Cookie)> FormAsync(WebApplicationFactory<Program> app)
    {
        var page = await fixture.Client(app).GetAsync("/track", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var html = await page.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        return (Regex.Match(html, @"name=""__RequestVerificationToken"" type=""hidden"" value=""([^""]+)""").Groups[1].Value,
            string.Join("; ", page.Headers.GetValues("Set-Cookie").Select(c => c.Split(';')[0])));
    }

    private async Task<HttpStatusCode> SendAsync(WebApplicationFactory<Program> app, (string Token, string Cookie) form)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/track")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = form.Token, ["number"] = "PEEK000001", ["phone"] = "0900000000" }),
        };
        request.Headers.Add("Cookie", form.Cookie);
        return (await fixture.Client(app).SendAsync(request, TestContext.Current.CancellationToken)).StatusCode;
    }

    [Fact]
    public async Task Without_the_settings_the_key_is_stored_as_before()
    {
        var connection = await NoKeysAsync();
        await using var app = App(connection);

        await FormAsync(app);

        Assert.False(IsEncrypted(Assert.Single(await StoredKeysAsync(connection))));
    }

    [Fact]
    public async Task With_a_certificate_the_key_is_stored_encrypted_and_read_again_after_a_restart()
    {
        var connection = await NoKeysAsync();
        var pfx = NewPfx();
        await using var first = App(connection, pfx, Password);
        var form = await FormAsync(first);
        await using var restarted = App(connection, pfx, Password);

        Assert.True(IsEncrypted(Assert.Single(await StoredKeysAsync(connection))));
        Assert.NotEqual(HttpStatusCode.BadRequest, await SendAsync(restarted, form));
    }

    // What staging looks like between the deploy with the certificate and the removal of the old keys.
    [Fact]
    public async Task An_old_unencrypted_key_is_still_read_once_a_certificate_is_set()
    {
        var connection = await NoKeysAsync();
        await using var before = App(connection);
        var form = await FormAsync(before);
        await using var after = App(connection, NewPfx(), Password);

        Assert.NotEqual(HttpStatusCode.BadRequest, await SendAsync(after, form));
        Assert.False(IsEncrypted(Assert.Single(await StoredKeysAsync(connection))));
    }

    [Fact]
    public async Task Once_the_old_key_is_removed_the_next_one_is_encrypted()
    {
        var connection = await NoKeysAsync();
        await using var before = App(connection);
        await FormAsync(before);
        await RemoveKeysAsync(connection);

        await using var after = App(connection, NewPfx(), Password);
        var page = await fixture.Client(after).GetAsync("/admin/login", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.True(IsEncrypted(Assert.Single(await StoredKeysAsync(connection))));
    }

    // A lost or replaced certificate: the site must keep serving. The old key cannot be read, so what it signed is refused.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_key_that_cannot_be_decrypted_is_replaced_and_what_it_signed_is_refused(bool anotherCertificate)
    {
        var connection = await NoKeysAsync();
        await using var first = App(connection, NewPfx(), Password);
        var old = await FormAsync(first);
        await using var second = anotherCertificate ? App(connection, NewPfx(), Password) : App(connection);

        var fresh = await FormAsync(second);

        Assert.Equal(HttpStatusCode.BadRequest, await SendAsync(second, old));
        Assert.NotEqual(HttpStatusCode.BadRequest, await SendAsync(second, fresh));
        Assert.Equal(2, (await StoredKeysAsync(connection)).Count);
    }

    [Theory]
    [InlineData("pfx-only")]
    [InlineData("password-only")]
    [InlineData("not-base64")]
    [InlineData("not-a-pfx")]
    [InlineData("wrong-password")]
    [InlineData("no-private-key")]
    public void A_setting_that_cannot_work_stops_the_start_and_names_the_setting_without_its_value(string what)
    {
        var pfx = what switch
        {
            "password-only" => "",
            "not-base64" => "this is ? not base64",
            "not-a-pfx" => Convert.ToBase64String("just some text"u8.ToArray()),
            "no-private-key" => NewPfx(withPrivateKey: false),
            _ => NewPfx(),
        };
        var password = what switch { "pfx-only" => "", "wrong-password" => "another-password", _ => Password };

        var error = Assert.Throws<InvalidOperationException>(() => DataProtectionCertificate.FromConfiguration(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [DataProtectionCertificate.PfxKey] = pfx, [DataProtectionCertificate.PasswordKey] = password })
            .Build()));

        Assert.Contains("DataProtection:Certificate", error.Message);
        var whole = error.ToString();
        Assert.DoesNotContain(Password, whole);
        Assert.DoesNotContain("another-password", whole);
        if (pfx.Length > 0)
        {
            Assert.DoesNotContain(pfx, whole);
        }
    }

    [Fact]
    public void The_start_up_line_says_whether_a_certificate_is_in_use()
    {
        Assert.Equal("Data Protection keys: stored unencrypted (no certificate set).", DataProtectionCertificate.Describe(null));

        using var certificate = DataProtectionCertificate.FromConfiguration(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [DataProtectionCertificate.PfxKey] = NewPfx(), [DataProtectionCertificate.PasswordKey] = Password })
            .Build())!;

        Assert.Equal($"Data Protection keys: encrypted with certificate {certificate.Thumbprint}.", DataProtectionCertificate.Describe(certificate));
    }
}
