using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Peekbox.Web.Services;

namespace Peekbox.Tests;

// The public address (Site:BaseUrl) and the start-up warnings.
public class SiteAddressTests
{
    private static IConfiguration Config(params (string Key, string? Value)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value))).Build();

    [Theory]
    [InlineData("https://shop.example", "https://shop.example")]
    [InlineData("https://shop.example/", "https://shop.example")]
    [InlineData("  http://localhost:5090  ", "http://localhost:5090")]
    public void A_good_address_is_kept_without_a_slash(string raw, string expected) =>
        Assert.Equal(expected, SiteAddress.FromConfiguration(Config(("Site:BaseUrl", raw))).BaseUrl);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void No_setting_means_the_request_is_used(string? raw)
    {
        var address = SiteAddress.FromConfiguration(Config(("Site:BaseUrl", raw)));

        Assert.Null(address.BaseUrl);
        var context = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        context.Request.Scheme = "https";
        context.Request.Host = new Microsoft.AspNetCore.Http.HostString("asked.example");
        Assert.Equal("https://asked.example", address.Origin(context.Request));
    }

    [Theory]
    [InlineData("shop.example")]
    [InlineData("ftp://shop.example")]
    [InlineData("https://shop.example/vi")]
    [InlineData("https://shop.example/?a=1")]
    [InlineData("https://user:pw@shop.example")]
    [InlineData("not a url")]
    public void A_bad_address_stops_the_app_with_a_message(string raw)
    {
        var error = Assert.Throws<InvalidOperationException>(() => SiteAddress.FromConfiguration(Config(("Site:BaseUrl", raw))));

        Assert.Contains("Site:BaseUrl", error.Message);
    }
}

public class StartupWarningsTests
{
    private sealed class Env(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "Peekbox";
        public string ContentRootPath { get; set; } = "";
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
    }

    private static readonly (string, string?)[] Shipped =
    [
        ("AllowedHosts", "*"), ("ForwardedHeaders:Hops", "0"), ("Shop:Phone", "0900 000 001"), ("Shop:Email", "hello@peekbox.example"),
    ];

    private static IReadOnlyList<string> Find(string environment, params (string Key, string? Value)[] values) =>
        StartupWarnings.Find(
            new ConfigurationBuilder().AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value))).Build(),
            new Env(environment));

    private static readonly (string, string?)[] Ready =
    [
        ("Site:BaseUrl", "https://shop.example"), ("ForwardedHeaders:Hops", "2"), ("AllowedHosts", "shop.example"),
        ("Shop:Phone", "028 3822 1234"), ("Shop:Email", "hi@shop.example.vn"),
    ];

    [Fact]
    public void Development_says_nothing() => Assert.Empty(Find("Development", Shipped));

    [Fact]
    public void The_shipped_settings_in_production_name_every_thing_left_open()
    {
        var warnings = Find("Production", Shipped);

        Assert.Contains(warnings, w => w.StartsWith("Site:BaseUrl", StringComparison.Ordinal));
        Assert.Contains(warnings, w => w.StartsWith("ForwardedHeaders:Hops", StringComparison.Ordinal));
        Assert.Contains(warnings, w => w.StartsWith("AllowedHosts", StringComparison.Ordinal));
        Assert.Contains(warnings, w => w.StartsWith("Shop:Phone", StringComparison.Ordinal));
        Assert.Contains(warnings, w => w.StartsWith("Payment is a stand-in", StringComparison.Ordinal));
        Assert.Contains(warnings, w => w.StartsWith("Email is a stand-in", StringComparison.Ordinal));
    }

    [Fact]
    public void ZaloPay_mode_no_longer_says_that_payment_is_a_stand_in()
    {
        var warnings = Find("Production", Ready.Append(("Payment:Mode", "ZaloPay")).ToArray());

        Assert.DoesNotContain(warnings, w => w.StartsWith("Payment is a stand-in", StringComparison.Ordinal));
        Assert.Contains(warnings, w => w.StartsWith("Email is a stand-in", StringComparison.Ordinal));
    }

    [Fact]
    public void Email_in_send_mode_is_not_a_stand_in_and_a_half_set_send_mode_says_what_is_missing()
    {
        var sending = Find("Production", Ready.Concat([("Email:Mode", "send"), ("Email:ResendApiKey", "k"), ("Email:From", "a@b.vn")]).ToArray());
        Assert.DoesNotContain(sending, w => w.StartsWith("Email is a stand-in", StringComparison.Ordinal));

        var half = Find("Production", Ready.Concat([("Email:Mode", "send")]).ToArray());
        Assert.Contains(half, w => w.StartsWith("Email is a stand-in: Email:Mode is send but", StringComparison.Ordinal));
    }

    [Fact]
    public void A_site_with_every_setting_still_says_what_is_a_stand_in()
    {
        var warnings = Find("Production", Ready);

        Assert.Equal(2, warnings.Count);
        Assert.All(warnings, w => Assert.Contains("stand-in", w));
    }

    [Theory]
    [InlineData("Demo:Enabled", "true", "Demo:Enabled")]
    [InlineData("Email:LogBody", "true", "Email:LogBody")]
    [InlineData("Shop:Phone", "0900000001", "Shop:Phone")]
    [InlineData("Shop:Email", "x@y.example", "Shop:Phone")]
    [InlineData("AllowedHosts", "", "AllowedHosts")]
    [InlineData("ForwardedHeaders:Hops", "0", "ForwardedHeaders:Hops")]
    [InlineData("Site:BaseUrl", "", "Site:BaseUrl")]
    public void Each_setting_left_open_is_named_alone(string key, string value, string startsWith)
    {
        var settings = Ready.Where(r => r.Item1 != key).Append((key, (string?)value)).ToArray();

        var warnings = Find("Production", settings);

        Assert.Contains(warnings, w => w.StartsWith(startsWith, StringComparison.Ordinal));
        Assert.Equal(3, warnings.Count);   // that one and the two stand-ins
    }
}

[Collection(DatabaseCollection.Name)]
public class PublicAddressPageTests(PeekboxFixture fixture)
{
    [Fact]
    public async Task The_shared_address_uses_Site_BaseUrl_whatever_host_the_visitor_asked_for()
    {
        await using var set = fixture.Factory.WithWebHostBuilder(b => b.UseSetting("Site:BaseUrl", "https://shop.example"));
        var client = fixture.Client(set);
        client.DefaultRequestHeaders.Host = "internal.local";

        var html = await new Visitor(client).PageAsync("/items/tra-sen");

        Assert.Contains("data-share-url=\"https://shop.example/items/tra-sen\"", html);
        Assert.Contains("<meta property=\"og:url\" content=\"https://shop.example/items/tra-sen\">", html);
        Assert.DoesNotContain("internal.local", html);
    }

    private sealed class ListProvider : ILoggerProvider
    {
        public List<string> Lines { get; } = [];
        public ILogger CreateLogger(string categoryName) => new Sink(Lines);
        public void Dispose() { }

        private sealed class Sink(List<string> lines) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                lock (lines) { lines.Add($"{logLevel}: {formatter(state, exception)}"); }
            }
        }
    }

    [Fact]
    public void A_production_start_writes_the_warnings_to_the_log()
    {
        var logs = new ListProvider();
        using var production = fixture.Factory.WithWebHostBuilder(b => b.UseEnvironment("Production").ConfigureLogging(l => l.AddProvider(logs)));

        _ = production.Services;   // the app is built and started here

        Assert.Contains(logs.Lines, l => l.StartsWith("Warning: Start-up check: Site:BaseUrl is not set", StringComparison.Ordinal));
    }
}
