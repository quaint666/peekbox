using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;

namespace Peekbox.Tests;

// (Production, where the cookies are the Secure __Host- ones.) A form page opened with a cookie that is not one the server made (an old one, a damaged one, a made-up one) works: the visitor gets
// a new cookie. The framework also logs it as an error with a stack trace each time, so anyone could fill the log with a junk
// cookie; the level for that category is raised so the log keeps what needs a person (found in the repo review of 2026-12-21).
[Collection(DatabaseCollection.Name)]
public class AntiforgeryLogTests(PeekboxFixture fixture)
{
    private sealed class Capture : ILoggerProvider
    {
        public List<(string Category, LogLevel Level)> Entries { get; } = [];

        public ILogger CreateLogger(string categoryName) => new Sink(categoryName, Entries);

        public void Dispose() { }

        private sealed class Sink(string category, List<(string, LogLevel)> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                lock (entries) { entries.Add((category, logLevel)); }
            }
        }
    }

    [Fact]
    public async Task A_form_page_opened_with_a_made_up_cookie_works_and_is_not_an_error_in_the_log()
    {
        var logs = new Capture();
        using var app = fixture.Factory.WithWebHostBuilder(b => b.UseEnvironment("Production").ConfigureLogging(l => l.AddProvider(logs)));
        using var client = fixture.Client(app);
        var request = new HttpRequestMessage(HttpMethod.Get, "/builder");
        request.Headers.Add("Cookie", "__Host-Peekbox.Antiforgery=made-up");

        var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(response.Headers.GetValues("Set-Cookie"), c => c.StartsWith("__Host-Peekbox.Antiforgery=", StringComparison.Ordinal) && !c.StartsWith("__Host-Peekbox.Antiforgery=made-up", StringComparison.Ordinal));
        Assert.DoesNotContain(logs.Entries, e => e.Category.StartsWith("Microsoft.AspNetCore.Antiforgery", StringComparison.Ordinal) && e.Level >= LogLevel.Error);
    }
}
