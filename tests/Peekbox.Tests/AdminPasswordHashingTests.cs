using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Peekbox.Web.Data;
using Peekbox.Web.Services;

namespace Peekbox.Tests;

// What a password costs to guess: how many PBKDF2 iterations a stored hash has, and how many hashes the sign-in works on at once.
[Collection(DatabaseCollection.Name)]
public class AdminPasswordHashingTests(PeekboxFixture fixture)
{
    private const int Iterations = 220_000;

    // The framework's format 3: one marker byte, then the PRF and the iteration count as big-endian numbers.
    private static int IterationsOf(string hash) => (int)BinaryPrimitives.ReadUInt32BigEndian(Convert.FromBase64String(hash).AsSpan(5, 4));

    // The framework's hasher, noting every hash it is asked to check a password against.
    private sealed class RecordingHasher(IOptions<PasswordHasherOptions> options) : PasswordHasher<AdminUser>(options)
    {
        public static readonly ConcurrentQueue<string> Checked = new();

        public override PasswordVerificationResult VerifyHashedPassword(AdminUser user, string hashedPassword, string providedPassword)
        {
            Checked.Enqueue(hashedPassword);
            return base.VerifyHashedPassword(user, hashedPassword, providedPassword);
        }
    }

    private WebApplicationFactory<Program> App(int addressLimit = 100_000)
    {
        RecordingHasher.Checked.Clear();
        return fixture.Factory.WithWebHostBuilder(b => b
            .UseSetting("RateLimits:AdminLoginFailuresPer15Minutes", addressLimit.ToString())
            .ConfigureTestServices(services => services.AddScoped<IPasswordHasher<AdminUser>, RecordingHasher>()));
    }

    private async Task<Visitor> AtTheSignInPageAsync(WebApplicationFactory<Program> app)
    {
        var visitor = new Visitor(fixture.Client(app));
        await visitor.PageAsync("/admin/login");
        return visitor;
    }

    private static Task<HttpResponseMessage> SignInAsync(Visitor visitor, string userName, string password) =>
        visitor.PostAsync("/admin/login", new() { ["userName"] = userName, ["password"] = password });

    // Many sign-ins sent at the same moment, each from a browser that already has its form.
    private async Task<HttpStatusCode[]> BurstAsync(WebApplicationFactory<Program> app, int count, Func<int, string> userName)
    {
        var visitors = new List<Visitor>();
        for (var i = 0; i < count; i++)
        {
            visitors.Add(await AtTheSignInPageAsync(app));
        }

        var answers = await Task.WhenAll(visitors.Select((v, i) => Task.Run(() => SignInAsync(v, userName(i), "not-the-password"))));
        return answers.Select(a => a.StatusCode).ToArray();
    }

    [Fact]
    public async Task A_new_password_is_stored_with_220_000_iterations()
    {
        var name = await AdminTestKit.CreateUserAsync(fixture);

        Assert.Equal(Iterations, await AdminTestKit.WithUserAsync(fixture, name, (_, u) => Task.FromResult(IterationsOf(u.PasswordHash!))));
    }

    [Fact]
    public async Task An_older_weaker_hash_still_signs_in_and_is_stored_again_stronger()
    {
        var name = await AdminTestKit.CreateUserAsync(fixture);
        var weak = new PasswordHasher<AdminUser>(Options.Create(new PasswordHasherOptions { IterationCount = 100_000 }));
        await AdminTestKit.WithUserAsync(fixture, name, async (db, u) => { u.PasswordHash = weak.HashPassword(u, AdminTestKit.Password); return await db.SaveChangesAsync(); });

        var visitor = await AdminTestKit.SignedInAsync(fixture, name);

        Assert.Equal(Iterations, await AdminTestKit.WithUserAsync(fixture, name, (_, u) => Task.FromResult(IterationsOf(u.PasswordHash!))));
        Assert.Equal(HttpStatusCode.OK, (await visitor.GetAsync("/admin/account")).StatusCode);   // the new cookie carries the new stamp
    }

    // Otherwise the time of the answer tells which user names exist.
    [Fact]
    public async Task An_unknown_name_costs_as_much_as_a_real_one()
    {
        await using var app = App();

        await SignInAsync(await AtTheSignInPageAsync(app), "nobody-" + Guid.NewGuid().ToString("N")[..8], "not-the-password");

        Assert.Equal(Iterations, IterationsOf(Assert.Single(RecordingHasher.Checked)));
    }

    [Fact]
    public async Task When_every_hashing_slot_and_place_in_the_queue_is_taken_a_sign_in_is_turned_away_without_hashing()
    {
        await using var app = App();
        var visitor = await AtTheSignInPageAsync(app);
        var limits = app.Services.GetRequiredService<RateLimits>();
        var cancel = TestContext.Current.CancellationToken;
        var held = new[] { await limits.PasswordSlotAsync(cancel), await limits.PasswordSlotAsync(cancel) };
        var queued = Enumerable.Range(0, 10).Select(_ => limits.PasswordSlotAsync(cancel).AsTask()).ToList();

        var refused = await SignInAsync(visitor, "someone", "not-the-password");
        var code = await visitor.PostAsync("/admin/login/code", new() { ["pending"] = "x", ["code"] = "000000" });

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.Contains("Bạn đã thử quá nhiều lần.", WebUtility.HtmlDecode(await visitor.TextAsync(refused)));
        Assert.Equal(HttpStatusCode.TooManyRequests, code.StatusCode);
        Assert.Empty(RecordingHasher.Checked);

        foreach (var lease in held)
        {
            lease.Dispose();
        }

        foreach (var waiting in queued)
        {
            (await waiting).Dispose();
        }
    }

    // The address's limit is asked again once a slot is free, so guesses sent together cannot all slip past it. With two slots
    // at most one more than the limit gets through.
    [Fact]
    public async Task Guesses_sent_together_from_one_address_do_not_all_pass_its_limit()
    {
        await using var app = App(addressLimit: 3);

        await BurstAsync(app, 12, i => "nobody-" + i);

        Assert.InRange(RecordingHasher.Checked.Count, 3, 4);
    }

    // The same for one account's lockout: after the fifth wrong password at most one more, already in the other slot, is checked.
    [Fact]
    public async Task Guesses_sent_together_at_one_account_are_not_all_checked()
    {
        await using var app = App();
        var name = await AdminTestKit.CreateUserAsync(fixture);

        await BurstAsync(app, 12, _ => name);

        Assert.InRange(RecordingHasher.Checked.Count, 5, 6);
    }
}
