using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Peekbox.Web.Data;

namespace Peekbox.Tests;

// One throwaway PostgreSQL database for the whole test run. It is created on
// the server the app is configured for (the "Default" connection string, from
// user secrets or the environment), filled by the real migrations and seed, and
// dropped at the end. Your own development data is never touched.
public sealed class PeekboxFixture : IAsyncLifetime
{
    private readonly string _serverConnection;
    private readonly string _databaseName = $"peekbox_test_{Guid.NewGuid():N}";
    private readonly string _testConnection;
    private readonly List<string> _extraDatabases = [];

    public PeekboxFixture()
    {
        // Every app the tests make (the shared one and each WithWebHostBuilder) watches its files for changes. On Linux that
        // takes inotify instances, 128 per user by default, and with this many apps the limit was reached: a page then
        // answered 500 ("The configured user limit (128) on the number of inotify instances has been reached") in whichever
        // test came last. Polling instead needs none. Set before the first app is made; only the tests are affected.
        Environment.SetEnvironmentVariable("DOTNET_USE_POLLING_FILE_WATCHER", "true");
        _serverConnection = new ConfigurationBuilder()
            .AddUserSecrets<Program>()
            .AddEnvironmentVariables()
            .Build()["ConnectionStrings:Default"]
            ?? throw new InvalidOperationException(
                "The tests need a PostgreSQL server: set the connection string 'Default' (see docs/frontend-plan.md, section 2).");
        _testConnection = new NpgsqlConnectionStringBuilder(_serverConnection) { Database = _databaseName }.ConnectionString;
    }

    public WebApplicationFactory<Program> Factory { get; private set; } = null!;

    // A client that keeps no cookies and follows no redirect, so a test says exactly what it sends and sees every
    // answer. factory: an app made with WithWebHostBuilder (another setting); the shared app otherwise.
    // The address is https, like the live site: the app made as Production refuses a form page on plain http (the anti-forgery
    // cookie is Secure, see Program.cs). Nothing is encrypted, the test host has no network.
    public HttpClient Client(WebApplicationFactory<Program>? factory = null) =>
        (factory ?? Factory).CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false, HandleCookies = false });

    public async ValueTask InitializeAsync()
    {
        await RunOnServerAsync($"CREATE DATABASE \"{_databaseName}\"");
        MigrateAndSeed(_testConnection);
        // Every test request comes from the same (empty) address, so the order limit is raised for the whole run;
        // CheckoutTests makes its own app with a limit of 1 to see the "too many tries" page.
        Factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:Default", _testConnection)
            .UseSetting("RateLimits:OrdersPer15Minutes", "100000")
            .UseSetting("RateLimits:TrackPer15Minutes", "100000")
            .UseSetting("RateLimits:NewHampersPer15Minutes", "100000")
            .UseSetting("RateLimits:AdminLoginFailuresPer15Minutes", "100000")
            // An unpublished app (the test host, dotnet run) gets a GET/HEAD "{**path:file}" fallback from the static-asset
            // development handler, which turns a GET to a POST-only address into the 404 page; the published app has none
            // and answers 405. Off here, so the test host answers as the image does (RequestMapTests).
            .UseSetting("DisableStaticAssetNotFoundRuntimeFallback", "true")
            .ConfigureTestServices(services => services.AddSingleton<TimeProvider>(TestClock.Instance)));

    }

    // Migrate, not MigrateAsync: the seed is registered with UseSeeding, which is what the dotnet ef tools and migration bundles
    // run, so the tests exercise the same seed. MigrateAsync would need a second seed (UseAsyncSeeding). Done with a context of
    // its own, before any app starts: a real start always comes after the migration (the deployment's migrate step), and the
    // admin's first-owner check (AdminBootstrap) reads the user table when the app starts.
    private static void MigrateAndSeed(string connection)
    {
        var options = new DbContextOptionsBuilder<PeekboxDbContext>().UseNpgsql(connection).UseSeeding((context, _) => SeedData.Run(context)).Options;
        using var context = new PeekboxDbContext(options);
#pragma warning disable CA1849
        context.Database.Migrate();   // also runs the seed
#pragma warning restore CA1849
    }

    // A second, throwaway database, migrated and seeded like the main one but with no admin user (the main one gets users from
    // other tests). For the tests of the first-owner setup (AdminBootstrap), which only acts on an empty user table. Dropped at
    // the end of the run. Returns its connection string.
    public async Task<string> NewMigratedDatabaseAsync()
    {
        var name = $"peekbox_test_{Guid.NewGuid():N}";
        await RunOnServerAsync($"CREATE DATABASE \"{name}\"");
        _extraDatabases.Add(name);
        var connection = new NpgsqlConnectionStringBuilder(_serverConnection) { Database = name }.ConnectionString;
        MigrateAndSeed(connection);
        return connection;
    }

    // A throwaway database with nothing in it (not even the tables), for the tests of one migration step.
    public async Task<string> NewEmptyDatabaseAsync()
    {
        var name = $"peekbox_test_{Guid.NewGuid():N}";
        await RunOnServerAsync($"CREATE DATABASE \"{name}\"");
        _extraDatabases.Add(name);
        return new NpgsqlConnectionStringBuilder(_serverConnection) { Database = name }.ConnectionString;
    }

    public async ValueTask DisposeAsync()
    {
        await Factory.DisposeAsync();
        NpgsqlConnection.ClearAllPools();
        // A DROP DATABASE makes the server run an immediate checkpoint and wait for it. With the test databases of a whole run
        // (thousands of files) one checkpoint took 98 s on a PostgreSQL in Docker, past Npgsql's 30 s limit, and the first
        // timeout left every later database behind (38 after two runs). So the drops may take longer, and each is tried even when
        // another fails.
        var failures = new List<Exception>();
        foreach (var name in _extraDatabases.Append(_databaseName))
        {
            try
            {
                await RunOnServerAsync($"DROP DATABASE IF EXISTS \"{name}\" WITH (FORCE)", DropTimeoutSeconds);
            }
            catch (Exception exception)
            {
                failures.Add(exception);
            }
        }

        if (failures.Count > 0)
        {
            throw new AggregateException("Some test databases were not dropped.", failures);
        }
    }

    private const int DropTimeoutSeconds = 300;

    // Runs a function with a context on the test database.
    public async Task<T> WithDbAsync<T>(Func<PeekboxDbContext, Task<T>> action)
    {
        using var scope = Factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<PeekboxDbContext>());
    }

    private async Task RunOnServerAsync(string sql, int timeoutSeconds = 30)
    {
        await using var connection = new NpgsqlConnection(_serverConnection);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection) { CommandTimeout = timeoutSeconds };
        await command.ExecuteNonQueryAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class DatabaseCollection : ICollectionFixture<PeekboxFixture>
{
    public const string Name = "database";
}
