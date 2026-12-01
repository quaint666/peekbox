using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Peekbox.Web.Services.ZaloPay;

namespace Peekbox.Tests;

// ZaloPay, the foundation (wave 2): the settings and their checks, the three signatures, the client against a fake ZaloPay, and
// the two columns. The expected signatures were computed with Python's hmac, not with the code under test.
public class ZaloPayFoundationTests
{
    private static readonly ZaloPayOptions Options = new("https://sb-openapi.example", 2553, "key-one", "key-two");

    private static IConfiguration Config(params (string Key, string? Value)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value))).Build();

    private static (string, string?)[] Good => [
        ("Payment:Mode", "ZaloPay"), ("ZaloPay:Endpoint", "https://sb-openapi.zalopay.vn"), ("ZaloPay:AppId", "2553"),
        ("ZaloPay:Key1", "secret-one"), ("ZaloPay:Key2", "secret-two"), ("Site:BaseUrl", "https://peekbox-staging.example")];

    private static IConfiguration Without(string key, params (string, string?)[] extra) =>
        Config(Good.Where(g => g.Item1 != key).Concat(extra).ToArray());

    // ---- settings ----

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("StandIn")]
    [InlineData("standin")]
    public void No_mode_or_StandIn_needs_no_keys(string? mode)
    {
        var settings = PaymentSettings.FromConfiguration(Config(("Payment:Mode", mode)));

        Assert.Equal(PaymentMode.StandIn, settings.Mode);
        Assert.False(settings.UsesZaloPay);
        Assert.Null(settings.ZaloPay);
    }

    [Fact]
    public void ZaloPay_mode_reads_the_four_settings_and_drops_a_trailing_slash()
    {
        var settings = PaymentSettings.FromConfiguration(Without("ZaloPay:Endpoint", ("ZaloPay:Endpoint", "https://sb-openapi.zalopay.vn/")));

        Assert.True(settings.UsesZaloPay);
        Assert.Equal(new ZaloPayOptions("https://sb-openapi.zalopay.vn", 2553, "secret-one", "secret-two"), settings.ZaloPay);
    }

    [Fact]
    public void A_word_that_is_not_a_mode_stops_the_site()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => PaymentSettings.FromConfiguration(Config(("Payment:Mode", "Real"))));
        Assert.Contains("Payment:Mode must be StandIn or ZaloPay", ex.Message);
    }

    [Theory]
    [InlineData("ZaloPay:Endpoint", null, "ZaloPay:Endpoint is missing")]
    [InlineData("ZaloPay:Endpoint", "sb-openapi.zalopay.vn", "ZaloPay:Endpoint is not an absolute address")]
    [InlineData("ZaloPay:Endpoint", "http://sb-openapi.zalopay.vn", "ZaloPay:Endpoint must start with https://")]
    [InlineData("ZaloPay:Endpoint", "https://sb-openapi.zalopay.vn/v2", "ZaloPay:Endpoint must have no path")]
    [InlineData("ZaloPay:Endpoint", "https://sb-openapi.zalopay.vn/?a=1", "ZaloPay:Endpoint must not contain a user name, a query or a fragment")]
    [InlineData("ZaloPay:Endpoint", "https://sb openapi.zalopay.vn", "ZaloPay:Endpoint must not contain spaces")]
    [InlineData("ZaloPay:AppId", null, "ZaloPay:AppId is missing")]
    [InlineData("ZaloPay:AppId", "abc", "ZaloPay:AppId must be a number")]
    [InlineData("ZaloPay:AppId", "-5", "ZaloPay:AppId must be a number")]
    [InlineData("ZaloPay:Key1", null, "ZaloPay:Key1 is missing")]
    [InlineData("ZaloPay:Key2", "   ", "ZaloPay:Key2 is missing")]
    [InlineData("Site:BaseUrl", null, "Site:BaseUrl is missing")]
    [InlineData("Site:BaseUrl", "http://localhost:5090", "Site:BaseUrl is localhost")]
    public void ZaloPay_mode_with_a_wrong_or_missing_setting_stops_the_site_and_names_it(string key, string? value, string expected)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => PaymentSettings.FromConfiguration(Without(key, (key, value))));

        Assert.Contains(expected, ex.Message);
    }

    [Fact]
    public void An_error_message_and_the_options_text_never_hold_a_key_or_the_value_of_a_wrong_setting()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            PaymentSettings.FromConfiguration(Without("ZaloPay:Endpoint", ("ZaloPay:Endpoint", "http://leaky.example"))));
        Assert.DoesNotContain("leaky", ex.Message);
        Assert.DoesNotContain("secret-one", ex.Message);
        Assert.DoesNotContain("secret-two", ex.Message);

        var text = PaymentSettings.FromConfiguration(Config(Good)).ZaloPay!.ToString();
        Assert.DoesNotContain("secret-one", text);
        Assert.DoesNotContain("secret-two", text);
    }

    [Fact]
    public void Every_problem_is_listed_at_once()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => PaymentSettings.FromConfiguration(Config(("Payment:Mode", "ZaloPay"))));

        foreach (var name in new[] { "ZaloPay:Endpoint", "ZaloPay:AppId", "ZaloPay:Key1", "ZaloPay:Key2", "Site:BaseUrl" })
        {
            Assert.Contains(name, ex.Message);
        }
    }

    // ---- the app itself ----

    [Collection(DatabaseCollection.Name)]
    public class AppStart(PeekboxFixture fixture)
    {
        [Fact]
        public void The_app_does_not_start_in_ZaloPay_mode_with_a_key_missing()
        {
            using var factory = fixture.Factory.WithWebHostBuilder(b =>
            {
                b.UseSetting("Payment:Mode", "ZaloPay");
                b.UseSetting("ZaloPay:AppId", "2553");
            });

            var ex = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
            Assert.Contains("ZaloPay:Key1 is missing", ex.ToString());
        }

        [Fact]
        public void The_app_starts_in_ZaloPay_mode_with_every_setting_and_offers_the_gateway()
        {
            using var factory = fixture.Factory.WithWebHostBuilder(b =>
            {
                b.UseSetting("Payment:Mode", "ZaloPay");
                b.UseSetting("ZaloPay:Endpoint", "https://sb-openapi.zalopay.vn");
                b.UseSetting("ZaloPay:AppId", "2553");
                b.UseSetting("ZaloPay:Key1", "secret-one");
                b.UseSetting("ZaloPay:Key2", "secret-two");
                b.UseSetting("Site:BaseUrl", "https://peekbox-staging.example");
            });

            using var scope = factory.Services.CreateScope();
            Assert.True(scope.ServiceProvider.GetRequiredService<PaymentSettings>().UsesZaloPay);
            Assert.IsType<ZaloPayClient>(scope.ServiceProvider.GetRequiredService<IZaloPayGateway>());
        }

        [Fact]
        public void The_normal_app_is_a_stand_in_and_has_no_gateway()
        {
            using var scope = fixture.Factory.Services.CreateScope();
            Assert.False(scope.ServiceProvider.GetRequiredService<PaymentSettings>().UsesZaloPay);
            Assert.Null(scope.ServiceProvider.GetService<IZaloPayGateway>());
        }
    }

    // ---- signatures ----

    [Fact]
    public void The_create_signature_is_key1_over_the_seven_fields()
    {
        Assert.Equal(
            "84964425c77b1e6b7187777436f6d2b384cfbe2a7a22cd02518dbabcf4983480",
            ZaloPaySigner.Create(Options, "261130_42_1700000000000", "guest", 150000, 1700000000000, "{}", "[]"));
    }

    [Fact]
    public void The_query_signature_has_key1_inside_the_text_as_well()
    {
        Assert.Equal("69eaf3e1d84e1e18943e13f347589d4c35b45563cc1d8600ab871664c78d279b", ZaloPaySigner.Query(Options, "261130_42_1700000000000"));
    }

    [Fact]
    public void The_callback_signature_is_key2_over_the_raw_data_text()
    {
        const string data = "{\"app_trans_id\":\"261130_42_1\",\"amount\":150000}";

        Assert.Equal("f25f46b5e00cacc8bf3ac6f52a9835d3121e110bf1304a61e3b8d8e51139885f", ZaloPaySigner.Callback(Options, data));
        Assert.True(ZaloPaySigner.CallbackIsValid(Options, data, ZaloPaySigner.Callback(Options, data)));
        Assert.True(ZaloPaySigner.CallbackIsValid(Options, data, ZaloPaySigner.Callback(Options, data).ToUpperInvariant()));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not hex")]
    [InlineData("abc")]                                   // odd length
    [InlineData("f25f46b5e00cacc8bf3ac6f52a9835d3")]      // too short
    [InlineData("00000000000000000000000000000000000000000000000000000000000000000000")]   // too long
    public void A_wrong_callback_signature_is_false_and_never_an_exception(string mac)
    {
        Assert.False(ZaloPaySigner.CallbackIsValid(Options, "{\"amount\":1}", mac));
    }

    [Fact]
    public void A_signature_made_with_the_wrong_key_or_for_changed_data_is_refused()
    {
        const string data = "{\"amount\":150000}";
        var other = Options with { Key2 = "key-two-changed" };

        Assert.False(ZaloPaySigner.CallbackIsValid(Options, data, ZaloPaySigner.Callback(other, data)));
        Assert.False(ZaloPaySigner.CallbackIsValid(Options, "{\"amount\":150001}", ZaloPaySigner.Callback(Options, data)));
        Assert.False(ZaloPaySigner.CallbackIsValid(Options, data, ZaloPaySigner.Query(Options, data)));   // the recipes are not interchangeable
    }

    [Fact]
    public void A_payment_attempt_id_is_the_vietnam_day_the_peekbox_mark_the_order_and_the_milliseconds()
    {
        var id = AppTransId.New(new DateOnly(2026, 11, 30), 42, DateTimeOffset.FromUnixTimeMilliseconds(1700000000123));

        Assert.Equal($"261130_{AppTransId.Mark}42_1700000000123", id);
        Assert.True(AppTransId.New(new DateOnly(2026, 11, 30), int.MaxValue, DateTimeOffset.MaxValue.AddYears(-7000)).Length <= AppTransId.MaxLength);
    }

    // ---- the client, against a fake ZaloPay ----

    private sealed class FakeZaloPay(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> answer) : HttpMessageHandler
    {
        public List<(Uri? Uri, string Body)> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls.Add((request.RequestUri, await request.Content!.ReadAsStringAsync(cancellationToken)));
            return await answer(request, cancellationToken);
        }
    }

    private static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static (ZaloPayClient Client, FakeZaloPay Fake) Client(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> answer, TimeSpan? timeout = null)
    {
        var fake = new FakeZaloPay(answer);
        var clock = new FakeClock(DateTimeOffset.FromUnixTimeMilliseconds(1700000000000));
        return (new ZaloPayClient(new HttpClient(fake), Options, clock, timeout), fake);
    }

    private sealed class FakeClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    [Fact]
    public async Task Create_posts_the_signed_fields_as_json_numbers_to_v2_create_and_reads_the_order_url()
    {
        var (client, fake) = Client((_, _) => Task.FromResult(Json("{\"return_code\":1,\"return_message\":\"Giao dich thanh cong\",\"order_url\":\"https://pay.example/x\",\"zp_trans_token\":\"t\"}")));

        var created = await client.CreateAsync("261130_42_1700000000000", 150000, "Peekbox don hang PEEK000042", "https://peekbox.example/api/payments/zalopay/ipn", "https://peekbox.example/orders/tok", 1800, TestContext.Current.CancellationToken);

        Assert.True(created.Succeeded);
        Assert.Equal("https://pay.example/x", created.OrderUrl);
        var call = Assert.Single(fake.Calls);
        Assert.Equal("https://sb-openapi.example/v2/create", call.Uri?.ToString());
        var body = JsonDocument.Parse(call.Body).RootElement;
        Assert.Equal(2553, body.GetProperty("app_id").GetInt64());                  // a number, not a text
        Assert.Equal(150000, body.GetProperty("amount").GetInt64());
        Assert.Equal(1700000000000, body.GetProperty("app_time").GetInt64());
        Assert.Equal("https://peekbox.example/api/payments/zalopay/ipn", body.GetProperty("callback_url").GetString());
        Assert.Equal(1800, body.GetProperty("expire_duration_seconds").GetInt32());
        // The customer comes back to our order page; the same text is signed and sent. The mac was computed outside the code (HMAC-SHA256, key1).
        Assert.Equal("{\"redirecturl\":\"https://peekbox.example/orders/tok\"}", body.GetProperty("embed_data").GetString());
        Assert.Equal("49a690d777f84c2f745cee75527717af196b7e3db21e4828c0a89fc2da506831", body.GetProperty("mac").GetString());
        Assert.DoesNotContain("key-one", call.Body);
        Assert.DoesNotContain("key-two", call.Body);
    }

    [Fact]
    public async Task The_codes_and_words_of_ZaloPays_answers_are_read_for_the_log_and_cut_short()
    {
        var longText = new string('x', 500);
        var (client, _) = Client((request, _) => Task.FromResult(Json(request.RequestUri!.AbsolutePath.EndsWith("create", StringComparison.Ordinal)
            ? "{\"return_code\":2,\"return_message\":\"Giao dich that bai\",\"sub_return_code\":-401,\"sub_return_message\":\"" + longText + "\"}"
            : "{\"return_code\":3,\"is_processing\":true,\"amount\":0,\"return_message\":\"Chua thanh toan\",\"sub_return_code\":-49,\"sub_return_message\":\"Don hang chua thanh toan\"}")));

        var created = await client.CreateAsync("a", 1, "d", "https://x.example/i", "https://x.example/o", 1800, TestContext.Current.CancellationToken);
        var queried = await client.QueryAsync("a", TestContext.Current.CancellationToken);

        Assert.Equal((2, -401, "Giao dich that bai"), (created.ReturnCode, created.SubReturnCode, created.Message));
        Assert.Equal(200, created.SubMessage.Length);   // cut short
        Assert.Equal((3, -49, true, "Chua thanh toan", "Don hang chua thanh toan"), (queried.ReturnCode, queried.SubReturnCode, queried.IsProcessing, queried.Message, queried.SubMessage));
    }

    [Fact]
    public async Task Create_that_ZaloPay_refuses_is_a_result_not_an_exception()
    {
        var (client, _) = Client((_, _) => Task.FromResult(Json("{\"return_code\":-49,\"return_message\":\"Giao dich bi tu choi\"}")));

        var created = await client.CreateAsync("a", 1, "d", "https://x.example/i", "https://x.example/o", 1800, TestContext.Current.CancellationToken);

        Assert.False(created.Succeeded);
        Assert.Equal(-49, created.ReturnCode);
        Assert.Equal("Giao dich bi tu choi", created.Message);
    }

    [Fact]
    public async Task Query_posts_to_v2_query_and_reads_paid_amount_and_the_zalopay_transaction_id()
    {
        var (client, fake) = Client((_, _) => Task.FromResult(Json("{\"return_code\":1,\"is_processing\":false,\"amount\":150000,\"zp_trans_id\":220101000012345}")));

        var queried = await client.QueryAsync("261130_42_1700000000000", TestContext.Current.CancellationToken);

        Assert.True(queried.Paid);
        Assert.False(queried.IsProcessing);
        Assert.Equal(150000, queried.Amount);
        Assert.Equal("220101000012345", queried.ZpTransId);   // a number in the answer, kept as text
        var call = Assert.Single(fake.Calls);
        Assert.Equal("https://sb-openapi.example/v2/query", call.Uri?.ToString());
        var body = JsonDocument.Parse(call.Body).RootElement;
        Assert.Equal("69eaf3e1d84e1e18943e13f347589d4c35b45563cc1d8600ab871664c78d279b", body.GetProperty("mac").GetString());
    }

    [Fact]
    public async Task Query_that_says_still_processing_is_not_paid()
    {
        var (client, _) = Client((_, _) => Task.FromResult(Json("{\"return_code\":3,\"is_processing\":true,\"amount\":0}")));

        var queried = await client.QueryAsync("a", TestContext.Current.CancellationToken);

        Assert.False(queried.Paid);
        Assert.True(queried.IsProcessing);
    }

    [Theory]
    [InlineData(500, "{\"return_code\":1}")]
    [InlineData(200, "<html>bad gateway</html>")]
    [InlineData(200, "[1,2]")]
    [InlineData(200, "")]
    public async Task A_server_error_or_an_answer_that_is_not_a_json_object_is_one_kind_of_failure(int status, string body)
    {
        var (client, _) = Client((_, _) => Task.FromResult(Json(body, (HttpStatusCode)status)));

        await Assert.ThrowsAsync<ZaloPayUnavailableException>(() => client.QueryAsync("a", TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<ZaloPayUnavailableException>(() => client.CreateAsync("a", 1, "d", "https://x.example/i", "https://x.example/o", 1800, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_network_failure_is_the_same_kind_of_failure_and_the_message_holds_no_key()
    {
        var (client, _) = Client((_, _) => throw new HttpRequestException("connection refused"));

        var ex = await Assert.ThrowsAsync<ZaloPayUnavailableException>(() => client.QueryAsync("a", TestContext.Current.CancellationToken));
        Assert.DoesNotContain("key-one", ex.Message);
    }

    [Fact]
    public async Task A_call_that_hangs_is_cut_off_after_the_timeout_and_a_visitors_own_cancel_is_not_hidden()
    {
        static async Task<HttpResponseMessage> Hang(HttpRequestMessage _, CancellationToken token)
        {
            await Task.Delay(Timeout.Infinite, token);
            return Json("{}");
        }

        var (slow, _) = Client(Hang, TimeSpan.FromMilliseconds(100));
        var ex = await Assert.ThrowsAsync<ZaloPayUnavailableException>(() => slow.QueryAsync("a", TestContext.Current.CancellationToken));
        Assert.Contains("did not answer", ex.Message);

        var (patient, _) = Client(Hang, TimeSpan.FromSeconds(30));
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => patient.QueryAsync("a", cancel.Token));
    }

    // ---- the two columns ----

    [Collection(DatabaseCollection.Name)]
    public class Columns(PeekboxFixture fixture)
    {
        [Fact]
        public async Task Two_orders_cannot_share_a_payment_attempt_id_but_any_number_can_have_none()
        {
            var day = AdminOrdersKit.Day();
            var first = await AdminOrdersKit.OrderAsync(fixture, day);
            var second = await AdminOrdersKit.OrderAsync(fixture, day);
            var third = await AdminOrdersKit.OrderAsync(fixture, day);   // three orders with null ids: allowed
            var id = $"zp_{Guid.NewGuid():N}"[..30];

            await fixture.WithDbAsync(db => db.Orders.Where(o => o.Id == first).ExecuteUpdateAsync(s => s.SetProperty(o => o.AppTransId, id).SetProperty(o => o.ZpTransId, "123")));

            await Assert.ThrowsAnyAsync<Exception>(() =>
                fixture.WithDbAsync(db => db.Orders.Where(o => o.Id == second).ExecuteUpdateAsync(s => s.SetProperty(o => o.AppTransId, id))));
            Assert.Null((await AdminOrdersKit.ReloadAsync(fixture, third)).AppTransId);
            var kept = await AdminOrdersKit.ReloadAsync(fixture, first);
            Assert.Equal((id, "123"), (kept.AppTransId, kept.ZpTransId));
            Assert.Null((await AdminOrdersKit.ReloadAsync(fixture, second)).AppTransId);
        }
    }
}
