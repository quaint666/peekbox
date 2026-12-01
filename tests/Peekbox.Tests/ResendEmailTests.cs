using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Peekbox.Web.Services.Email;

namespace Peekbox.Tests;

// The real sender (decision 2026-12-01): what it puts on the wire and when it is on. No test here, and no other test, ever calls
// Resend: the handler below answers instead.
public class ResendEmailTests
{
    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<(HttpRequestMessage Request, string Body)> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls.Add((request, await request.Content!.ReadAsStringAsync(cancellationToken)));
            return answer(request);
        }
    }

    private static readonly EmailSettings Settings = new(true, "re_SECRET_KEY", "Peekbox <shop@mail.peekbox.example>", null, false);

    private static IConfiguration Config(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value))).Build();

    [Fact]
    public async Task A_send_is_one_authorised_post_with_the_idempotency_key_and_the_text_as_plain_text()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        var sender = new ResendEmailSender(new HttpClient(handler), Settings);

        await sender.SendAsync(new EmailMessage("ten@example.com", "Chủ đề", "Nội dung", "order-confirmation/PEEK000001"), TestContext.Current.CancellationToken);

        var (request, body) = Assert.Single(handler.Calls);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://api.resend.com/emails", request.RequestUri!.ToString());
        Assert.Equal(new AuthenticationHeaderValue("Bearer", "re_SECRET_KEY"), request.Headers.Authorization);
        Assert.Equal("order-confirmation/PEEK000001", Assert.Single(request.Headers.GetValues("Idempotency-Key")));
        using var json = JsonDocument.Parse(body);
        Assert.Equal("Peekbox <shop@mail.peekbox.example>", json.RootElement.GetProperty("from").GetString());
        Assert.Equal("ten@example.com", Assert.Single(json.RootElement.GetProperty("to").EnumerateArray()).GetString());
        Assert.Equal("Chủ đề", json.RootElement.GetProperty("subject").GetString());
        Assert.Equal("Nội dung", json.RootElement.GetProperty("text").GetString());
    }

    [Fact]
    public async Task A_message_without_a_key_sends_no_idempotency_header()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));

        await new ResendEmailSender(new HttpClient(handler), Settings).SendAsync(new EmailMessage("a@b.vn", "s", "t"), TestContext.Current.CancellationToken);

        Assert.False(Assert.Single(handler.Calls).Request.Headers.Contains("Idempotency-Key"));
    }

    [Fact]
    public async Task A_refusal_throws_with_the_status_only_never_the_key_the_address_or_the_text()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.UnprocessableEntity) { Content = new StringContent("bad address ten@example.com re_SECRET_KEY") });

        var error = await Assert.ThrowsAsync<EmailSendException>(() =>
            new ResendEmailSender(new HttpClient(handler), Settings).SendAsync(new EmailMessage("ten@example.com", "s", "Nguyễn Văn A"), TestContext.Current.CancellationToken));

        Assert.Equal("Resend answered HTTP 422.", error.Message);
    }

    [Fact]
    public async Task A_network_failure_and_a_slow_answer_both_become_an_EmailSendException()
    {
        var down = new StubHandler(_ => throw new HttpRequestException("connection refused to ten@example.com"));
        var error = await Assert.ThrowsAsync<EmailSendException>(() => new ResendEmailSender(new HttpClient(down), Settings).SendAsync(new EmailMessage("ten@example.com", "s", "t"), TestContext.Current.CancellationToken));
        Assert.DoesNotContain("ten@example.com", error.Message);

        var slow = new HttpClient(new DelayHandler());
        await Assert.ThrowsAsync<EmailSendException>(() =>
            new ResendEmailSender(slow, Settings, TimeSpan.FromMilliseconds(50)).SendAsync(new EmailMessage("a@b.vn", "s", "t"), TestContext.Current.CancellationToken));
    }

    private sealed class DelayHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    [Theory]
    [InlineData("send", "re_key", "a@b.vn", true)]
    [InlineData("Send", "re_key", "a@b.vn", false)]     // only the exact word sends: fail closed
    [InlineData("send ", "re_key", "a@b.vn", true)]     // trimmed
    [InlineData("send", "", "a@b.vn", false)]           // no key
    [InlineData("send", "re_key", "", false)]           // no from address
    [InlineData("log", "re_key", "a@b.vn", false)]
    [InlineData("", "re_key", "a@b.vn", false)]
    public void Only_the_word_send_with_a_key_and_a_from_address_turns_sending_on(string mode, string key, string from, bool sends)
    {
        var settings = EmailSettings.FromConfiguration(Config(("Email:Mode", mode), ("Email:ResendApiKey", key), ("Email:From", from)));

        Assert.Equal(sends, settings.Send);
    }

    [Fact]
    public void Nothing_set_is_the_log_stand_in_and_the_key_is_not_printed()
    {
        var none = EmailSettings.FromConfiguration(Config());
        Assert.False(none.Send);
        Assert.Null(none.ShopNotificationTo);

        var shop = EmailSettings.FromConfiguration(Config(("Email:Mode", "send"), ("Email:ResendApiKey", "re_SECRET_KEY"), ("Email:From", "x@y.vn"), ("Email:ShopNotificationTo", " shop@y.vn ")));
        Assert.Equal("shop@y.vn", shop.ShopNotificationTo);
        Assert.DoesNotContain("re_SECRET_KEY", shop.ToString());
    }
}
