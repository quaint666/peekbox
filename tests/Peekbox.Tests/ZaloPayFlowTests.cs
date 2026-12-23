using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Peekbox.Web.Navigation;
using Microsoft.Extensions.Logging;
using Peekbox.Web.Data;
using Peekbox.Web.Services;
using Peekbox.Web.Services.ZaloPay;

using static Peekbox.Tests.TestDates;

namespace Peekbox.Tests;

// ZaloPay payments, end to end against a fake ZaloPay (wave 2): the checkout starts a payment, the order page shows the link and the
// "I have paid" check, the callback marks the order paid, the timer cancels unpaid orders, and the admin can check again and record a
// refund. The app runs with Payment:Mode ZaloPay and the gateway swapped for FakeZaloPay; ZaloPay itself is never called.
[Collection(DatabaseCollection.Name)]
public class ZaloPayFlowTests(PeekboxFixture fixture)
{
    internal static readonly ZaloPayOptions Options = new("https://sb-openapi.zalopay.vn", 2553, "secret-one", "secret-two");
    private const string Site = "https://peekbox-staging.example";

    internal sealed class FakeZaloPay : IZaloPayGateway
    {
        public List<(string Attempt, long Amount, string Description, string Callback, string Redirect, int Expire)> Creates { get; } = [];
        public List<string> Queries { get; } = [];
        public Func<string, ZaloPayCreated> OnCreate { get; set; } = attempt => new ZaloPayCreated(1, "ok", "https://pay.example/" + attempt);
        public Func<string, ZaloPayQueried> OnQuery { get; set; } = _ => new ZaloPayQueried(2, false, 0, null);

        public Task<ZaloPayCreated> CreateAsync(string appTransId, long amount, string description, string callbackUrl, string redirectUrl, int expireSeconds, CancellationToken cancellationToken = default)
        {
            lock (Creates)
            {
                Creates.Add((appTransId, amount, description, callbackUrl, redirectUrl, expireSeconds));
            }

            return Task.FromResult(OnCreate(appTransId));
        }

        public Task<ZaloPayQueried> QueryAsync(string appTransId, CancellationToken cancellationToken = default)
        {
            lock (Queries)
            {
                Queries.Add(appTransId);
            }

            return Task.FromResult(OnQuery(appTransId));
        }
    }

    // The fake that fails like a network does.
    private static ZaloPayCreated Down(string _) => throw new ZaloPayUnavailableException("ZaloPay v2/create did not answer in 6 seconds.");

    internal WebApplicationFactory<Program> App(FakeZaloPay fake, string? holdMinutes = null, ILoggerProvider? logs = null) =>
        fixture.Factory.WithWebHostBuilder(builder =>
        {
            if (logs is not null)
            {
                builder.ConfigureLogging(l => l.AddProvider(logs));
            }

            builder.UseSetting("Payment:Mode", "ZaloPay");
            builder.UseSetting("ZaloPay:Endpoint", Options.Endpoint);
            builder.UseSetting("ZaloPay:AppId", Options.AppId.ToString(CultureInfo.InvariantCulture));
            builder.UseSetting("ZaloPay:Key1", Options.Key1);
            builder.UseSetting("ZaloPay:Key2", Options.Key2);
            builder.UseSetting("Site:BaseUrl", Site);
            if (holdMinutes is not null)
            {
                builder.UseSetting("Payment:UnpaidHoldMinutes", holdMinutes);
            }

            builder.ConfigureTestServices(services => services.AddSingleton<IZaloPayGateway>(fake));
        });

    private async Task<string> HamperAsync()
    {
        var token = Guid.NewGuid().ToString("N");
        await fixture.WithDbAsync(async db =>
        {
            var hamper = new Hamper
            {
                Token = token, BudgetVnd = 500_000, DeliveryDate = Delivery.AddDays(60), PackagingId = "hard-bow",
                CreatedAt = TestClock.Instance.GetUtcNow(), UpdatedAt = TestClock.Instance.GetUtcNow(),
            };
            hamper.Items.Add(new HamperItem { ProductId = (await db.Products.SingleAsync(p => p.Slug == "tra-sen")).Id, Quantity = 1 });
            db.Hampers.Add(hamper);
            return await db.SaveChangesAsync();
        });
        return token;
    }

    // Checks out and says where it sent the visitor.
    private async Task<(Visitor Visitor, string Location)> CheckoutAsync(WebApplicationFactory<Program> app, string payment = "ZaloPay")
    {
        var visitor = new Visitor(fixture.Client(app), await HamperAsync());
        await visitor.PageAsync("/checkout");
        var ward = await fixture.WithDbAsync(db => db.Wards.AsNoTracking().OrderBy(w => w.SortOrder).FirstAsync(w => w.Ring == 1));
        var response = await visitor.PostAsync("/checkout", new Dictionary<string, string>
        {
            ["senderName"] = "Nguyễn Văn A", ["senderPhone"] = "0900000000", ["senderEmail"] = "ten@example.com",
            ["recipientName"] = "Trần Thị B", ["recipientPhone"] = "0900111111", ["ward"] = ward.Id.ToString(CultureInfo.InvariantCulture),
            ["street"] = "12 đường mẫu", ["window"] = "Morning", ["payment"] = payment,
        });
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return (visitor, response.Headers.Location!.OriginalString);
    }

    private static string TokenOf(string path) => Regex.Match(path, "/orders/([A-Za-z0-9_-]{43})").Groups[1].Value;

    private Task<Order> OrderAsync(string token) => fixture.WithDbAsync(db => db.Orders.AsNoTracking().SingleAsync(o => o.Token == token));

    private Task<Dictionary<string, int>> StockAsync() => AdminOrdersKit.StockAsync(fixture);

    // The callback ZaloPay would send, signed with key 2.
    internal static (string Body, string Data) Callback(string attempt, long amount, string zpTransId = "220101000012345", string? key2 = null)
    {
        var data = JsonSerializer.Serialize(new Dictionary<string, object> { ["app_id"] = 2553, ["app_trans_id"] = attempt, ["amount"] = amount, ["zp_trans_id"] = long.Parse(zpTransId, CultureInfo.InvariantCulture) });
        var mac = ZaloPaySigner.Callback(key2 is null ? Options : Options with { Key2 = key2 }, data);
        return (JsonSerializer.Serialize(new Dictionary<string, object> { ["data"] = data, ["mac"] = mac, ["type"] = 1 }), data);
    }

    private static async Task<(int Code, string Message)> PostCallbackAsync(HttpClient client, string body, string contentType = "application/json")
    {
        var response = await client.PostAsync("/api/payments/zalopay/ipn", new StringContent(body, Encoding.UTF8, contentType));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        return (json.GetProperty("return_code").GetInt32(), json.GetProperty("return_message").GetString()!);
    }

    // ---- the checkout ----

    [Fact]
    public async Task A_zalopay_checkout_saves_the_order_first_then_starts_the_payment_and_the_order_page_shows_the_link_once()
    {
        var stock = await StockAsync();
        try
        {
            var fake = new FakeZaloPay();
            await using var app = App(fake);
            var (visitor, location) = await CheckoutAsync(app);

            Assert.Matches("^/orders/[A-Za-z0-9_-]{43}$", location);
            var order = await OrderAsync(TokenOf(location));
            Assert.Equal((PaymentMethod.ZaloPay, PaymentStatus.Pending, OrderStatus.New), (order.PaymentMethod, order.PaymentStatus, order.Status));
            Assert.Equal(stock["tra-sen"] - 1, (await StockAsync())["tra-sen"]);
            Assert.Matches(@"^\d{6}_" + AppTransId.Mark + order.Id + @"_\d{13}$", order.AppTransId);

            var create = Assert.Single(fake.Creates);
            Assert.Equal((order.AppTransId, order.TotalVnd, Site + "/api/payments/zalopay/ipn", 1800), (create.Attempt, create.Amount, create.Callback, create.Expire));
            Assert.Equal($"Peekbox thanh toan don hang {order.Number}", create.Description);
            Assert.Equal(Site + SiteLinks.Order(order.Token), create.Redirect);   // the customer comes back to the order page, not to the app's registered address

            var page = await visitor.PageAsync(location);
            Assert.Contains($"<a class=\"btn btn--primary\" href=\"https://pay.example/{order.AppTransId}\" rel=\"noopener\">Thanh toán bằng ZaloPay</a>", page);
            Assert.Contains("Đơn hàng chưa được thanh toán. Bấm nút bên dưới để trả bằng ZaloPay (môi trường thử nghiệm, không trừ tiền thật).", page);
            Assert.Contains("Tôi đã thanh toán</button>", page);
            Assert.Contains("Thanh toán: <strong>Chưa thanh toán qua ZaloPay</strong>", page);
            BuilderItemsTests.AssertWellFormed("order with pay link", page);

            // The link is not stored: a reload shows the button, which makes a new attempt.
            var reload = await visitor.PageAsync(location);
            Assert.DoesNotContain("pay.example", reload);
            Assert.Contains($"action=\"{location}/payment/start\"", reload);
        }
        finally
        {
            await TestOrders.RestoreStockAsync(fixture, stock);
        }
    }

    [Fact]
    public async Task A_cash_order_in_zalopay_mode_never_calls_zalopay_and_has_no_pay_block()
    {
        var stock = await StockAsync();
        try
        {
            var fake = new FakeZaloPay();
            await using var app = App(fake);
            var (visitor, location) = await CheckoutAsync(app, "CashOnDelivery");

            var order = await OrderAsync(TokenOf(location));
            Assert.Equal((PaymentMethod.CashOnDelivery, PaymentStatus.Pending, (string?)null), (order.PaymentMethod, order.PaymentStatus, order.AppTransId));
            Assert.Empty(fake.Creates);
            Assert.DoesNotContain("Thanh toán bằng ZaloPay", await visitor.PageAsync(location));
        }
        finally
        {
            await TestOrders.RestoreStockAsync(fixture, stock);
        }
    }

    [Fact]
    public async Task When_zalopay_cannot_be_reached_the_order_is_kept_as_a_failed_payment_and_a_retry_with_zalopay_back_gives_the_link()
    {
        var stock = await StockAsync();
        try
        {
            var fake = new FakeZaloPay { OnCreate = Down };
            await using var app = App(fake);
            var (visitor, location) = await CheckoutAsync(app);

            Assert.Matches("^/orders/[A-Za-z0-9_-]{43}/payment$", location);
            var token = TokenOf(location);
            var first = await OrderAsync(token);
            Assert.Equal(PaymentStatus.Failed, first.PaymentStatus);
            Assert.Equal(stock["tra-sen"] - 1, (await StockAsync())["tra-sen"]);   // the box is kept
            var failed = await visitor.PageAsync(location);
            Assert.Contains("Chưa kết nối được ZaloPay. Đơn ", failed);
            Assert.Contains($"action=\"{location}/retry\"", failed);

            fake.OnCreate = attempt => new ZaloPayCreated(1, "ok", "https://pay.example/" + attempt);
            var retry = await visitor.PostAsync(location + "/retry", []);
            Assert.Equal($"/orders/{token}", retry.Headers.Location?.OriginalString);
            var second = await OrderAsync(token);
            Assert.Equal(PaymentStatus.Pending, second.PaymentStatus);
            Assert.NotEqual(first.AppTransId, second.AppTransId);   // a new id for every attempt
            Assert.Contains($"href=\"https://pay.example/{second.AppTransId}\"", await visitor.PageAsync($"/orders/{token}"));
        }
        finally
        {
            await TestOrders.RestoreStockAsync(fixture, stock);
        }
    }

    [Fact]
    public async Task ZaloPay_refusing_the_payment_is_the_same_as_not_reachable()
    {
        var stock = await StockAsync();
        try
        {
            var fake = new FakeZaloPay { OnCreate = _ => new ZaloPayCreated(-49, "refused", null) };
            await using var app = App(fake);
            var (_, location) = await CheckoutAsync(app);

            Assert.EndsWith("/payment", location);
            Assert.Equal(PaymentStatus.Failed, (await OrderAsync(TokenOf(location))).PaymentStatus);
        }
        finally
        {
            await TestOrders.RestoreStockAsync(fixture, stock);
        }
    }

    [Fact]
    public async Task The_pay_button_on_the_order_page_makes_a_new_attempt_each_time_and_shows_its_link()
    {
        var stock = await StockAsync();
        try
        {
            var fake = new FakeZaloPay();
            await using var app = App(fake);
            var (visitor, location) = await CheckoutAsync(app);
            var token = TokenOf(location);
            var first = (await OrderAsync(token)).AppTransId;
            await visitor.PageAsync(location);

            var press = await visitor.PostAsync($"/orders/{token}/payment/start", []);

            Assert.Equal(location, press.Headers.Location?.OriginalString);
            var second = (await OrderAsync(token)).AppTransId;
            Assert.NotEqual(first, second);
            Assert.Contains($"href=\"https://pay.example/{second}\"", await visitor.PageAsync(location));
            Assert.Equal(2, fake.Creates.Count);
        }
        finally
        {
            await TestOrders.RestoreStockAsync(fixture, stock);
        }
    }

    [Fact]
    public async Task The_pay_buttons_do_nothing_for_a_paid_a_cancelled_a_cash_or_an_unknown_order()
    {
        var stock = await StockAsync();
        try
        {
            var fake = new FakeZaloPay();
            await using var app = App(fake);
            var (visitor, location) = await CheckoutAsync(app);
            var token = TokenOf(location);
            var order = await OrderAsync(token);
            await visitor.PageAsync(location);

            await fixture.WithDbAsync(db => db.Orders.Where(o => o.Id == order.Id).ExecuteUpdateAsync(s => s.SetProperty(o => o.PaymentStatus, PaymentStatus.Paid)));
            var before = fake.Creates.Count;
            await visitor.PostAsync($"/orders/{token}/payment/start", []);
            Assert.Equal(before, fake.Creates.Count);
            Assert.DoesNotContain("Thanh toán bằng ZaloPay", await visitor.PageAsync(location));

            await fixture.WithDbAsync(db => db.Orders.Where(o => o.Id == order.Id).ExecuteUpdateAsync(s => s.SetProperty(o => o.PaymentStatus, PaymentStatus.Pending).SetProperty(o => o.Status, OrderStatus.Cancelled)));
            await visitor.PostAsync($"/orders/{token}/payment/start", []);
            Assert.Equal(before, fake.Creates.Count);

            var unknown = await visitor.PostAsync($"/orders/{new string('a', 43)}/payment/start", []);
            Assert.Equal(HttpStatusCode.Redirect, unknown.StatusCode);
            Assert.Equal(before, fake.Creates.Count);
        }
        finally
        {
            await TestOrders.RestoreStockAsync(fixture, stock);
        }
    }

    // ---- "Tôi đã thanh toán" ----

    [Fact]
    public async Task The_check_marks_the_order_paid_only_when_zalopay_says_so_for_the_exact_total()
    {
        var stock = await StockAsync();
        try
        {
            var fake = new FakeZaloPay();
            await using var app = App(fake);
            var (visitor, location) = await CheckoutAsync(app);
            var token = TokenOf(location);
            var order = await OrderAsync(token);
            await visitor.PageAsync(location);

            // Not paid, still working, wrong amount, ZaloPay down: the order stays as it is and the page says why.
            var cases = new (ZaloPayQueried? Answer, string Words)[]
            {
                (new ZaloPayQueried(2, false, 0, null), "ZaloPay chưa báo đơn này đã được thanh toán."),
                (new ZaloPayQueried(1, true, order.TotalVnd, "1"), "ZaloPay chưa báo đơn này đã được thanh toán."),
                (new ZaloPayQueried(1, false, order.TotalVnd - 1, "1"), "ZaloPay chưa báo đơn này đã được thanh toán."),
                (null, "Chưa kết nối được ZaloPay để kiểm tra."),
            };
            foreach (var (answer, words) in cases)
            {
                fake.OnQuery = _ => answer ?? throw new ZaloPayUnavailableException("down");
                await visitor.PostAsync($"/orders/{token}/payment/verify", []);
                Assert.Contains(words, await visitor.PageAsync(location));
                Assert.Equal(PaymentStatus.Pending, (await OrderAsync(token)).PaymentStatus);
            }

            // Paid, finished, for the total.
            fake.OnQuery = _ => new ZaloPayQueried(1, false, order.TotalVnd, "220101000012345");
            await visitor.PostAsync($"/orders/{token}/payment/verify", []);
            var paid = await OrderAsync(token);
            Assert.Equal((PaymentStatus.Paid, "220101000012345"), (paid.PaymentStatus, paid.ZpTransId));
            var page = await visitor.PageAsync(location);
            Assert.Contains("Đã nhận được thanh toán của bạn, cảm ơn bạn.", page);
            Assert.Contains("Thanh toán: <strong>Đã thanh toán qua ZaloPay (thử nghiệm)</strong>", page);   // sandbox money, not a stand-in
            Assert.DoesNotContain("Thanh toán bằng ZaloPay", page);

            // And the check always asks ZaloPay about the latest attempt, never trusts the click.
            Assert.All(fake.Queries, q => Assert.Equal(order.AppTransId, q));
        }
        finally
        {
            await TestOrders.RestoreStockAsync(fixture, stock);
        }
    }

    [Fact]
    public async Task The_check_without_any_attempt_asks_nobody()
    {
        var stock = await StockAsync();
        try
        {
            var fake = new FakeZaloPay();
            await using var app = App(fake);
            var (visitor, location) = await CheckoutAsync(app);
            var token = TokenOf(location);
            await fixture.WithDbAsync(db => db.Orders.Where(o => o.Token == token).ExecuteUpdateAsync(s => s.SetProperty(o => o.AppTransId, (string?)null)));
            await visitor.PageAsync(location);

            await visitor.PostAsync($"/orders/{token}/payment/verify", []);

            Assert.Empty(fake.Queries);
            Assert.Equal(PaymentStatus.Pending, (await OrderAsync(token)).PaymentStatus);
        }
        finally
        {
            await TestOrders.RestoreStockAsync(fixture, stock);
        }
    }

    // ---- the callback ----

    [Fact]
    public async Task A_signed_callback_marks_the_order_paid_and_a_repeat_changes_nothing()
    {
        var stock = await StockAsync();
        try
        {
            var fake = new FakeZaloPay();
            await using var app = App(fake);
            var (_, location) = await CheckoutAsync(app);
            var order = await OrderAsync(TokenOf(location));
            var client = fixture.Client(app);

            var (body, _) = Callback(order.AppTransId!, order.TotalVnd);
            Assert.Equal((1, "success"), await PostCallbackAsync(client, body));
            var paid = await OrderAsync(order.Token);
            Assert.Equal((PaymentStatus.Paid, "220101000012345"), (paid.PaymentStatus, paid.ZpTransId));

            await fixture.WithDbAsync(db => db.Orders.Where(o => o.Id == order.Id).ExecuteUpdateAsync(s => s.SetProperty(o => o.ZpTransId, "kept")));
            Assert.Equal((1, "success"), await PostCallbackAsync(client, body));   // ZaloPay sends it again
            Assert.Equal("kept", (await OrderAsync(order.Token)).ZpTransId);       // nothing was written a second time
        }
        finally
        {
            await TestOrders.RestoreStockAsync(fixture, stock);
        }
    }

    [Fact]
    public async Task A_callback_that_is_not_right_is_refused_and_changes_nothing()
    {
        var stock = await StockAsync();
        try
        {
            var fake = new FakeZaloPay();
            await using var app = App(fake);
            var (_, location) = await CheckoutAsync(app);
            var order = await OrderAsync(TokenOf(location));
            var client = fixture.Client(app);

            var wrongKey = Callback(order.AppTransId!, order.TotalVnd, key2: "not-our-key").Body;
            Assert.Equal((-1, "mac not equal"), await PostCallbackAsync(client, wrongKey));

            var wrongAmount = Callback(order.AppTransId!, order.TotalVnd - 1).Body;
            Assert.Equal((-1, "amount mismatch"), await PostCallbackAsync(client, wrongAmount));

            // Signed with the right key, but the data is not what we expect.
            string Sign(string data) => JsonSerializer.Serialize(new Dictionary<string, string> { ["data"] = data, ["mac"] = ZaloPaySigner.Callback(Options, data) });
            Assert.Equal(-1, (await PostCallbackAsync(client, Sign("not json"))).Code);
            Assert.Equal(-1, (await PostCallbackAsync(client, Sign("[1,2]"))).Code);
            Assert.Equal(-1, (await PostCallbackAsync(client, Sign("{\"amount\":1}"))).Code);
            Assert.Equal(-1, (await PostCallbackAsync(client, Sign("{\"app_trans_id\":\"x\",\"amount\":\"150000\"}"))).Code);

            // Not what ZaloPay sends at all.
            Assert.Equal(-1, (await PostCallbackAsync(client, "{}")).Code);
            Assert.Equal(-1, (await PostCallbackAsync(client, "[]")).Code);
            Assert.Equal(-1, (await PostCallbackAsync(client, "garbage")).Code);
            Assert.Equal(-1, (await PostCallbackAsync(client, "", "text/plain")).Code);
            Assert.Equal(-1, (await PostCallbackAsync(client, "{\"data\":5,\"mac\":[]}")).Code);
            Assert.Equal(-1, (await PostCallbackAsync(client, "{\"data\":\"a\",\"mac\":\"zz\"}")).Code);

            Assert.Equal(PaymentStatus.Pending, (await OrderAsync(order.Token)).PaymentStatus);
        }
        finally
        {
            await TestOrders.RestoreStockAsync(fixture, stock);
        }
    }

    [Fact]
    public async Task A_signed_callback_for_an_attempt_that_matches_no_order_is_acknowledged_so_it_stops()
    {
        var fake = new FakeZaloPay();
        await using var app = App(fake);

        var (body, _) = Callback("261130_999999999_1700000000000", 1000);
        Assert.Equal((1, "success"), await PostCallbackAsync(fixture.Client(app), body));
        var (odd, _) = Callback("not-ours", 1000);
        Assert.Equal((1, "success"), await PostCallbackAsync(fixture.Client(app), odd));
    }

    // What ZaloPay answers to create and to query is written to the log (return_code, sub_return_code and its words), so a payment page
    // that fails can be explained from the log; never the link, a key, the signature or anything of the buyer.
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
    public async Task The_codes_of_ZaloPays_answers_to_create_and_query_are_in_the_log_and_nothing_secret_is()
    {
        var stock = await StockAsync();
        try
        {
            var logs = new ListProvider();
            var fake = new FakeZaloPay
            {
                OnCreate = attempt => new ZaloPayCreated(1, "Giao dich thanh cong", "https://pay.example/secret-link-" + attempt, 7, "sub ok"),
                OnQuery = _ => new ZaloPayQueried(3, true, 0, null, "Chua thanh toan", -49, "Don hang chua thanh toan"),
            };
            await using var app = App(fake, logs: logs);
            var (_, location) = await CheckoutAsync(app);
            var order = await OrderAsync(TokenOf(location));

            using (var scope = app.Services.CreateScope())
            {
                await scope.ServiceProvider.GetRequiredService<ZaloPayPayments>().ConfirmAsync(order.Id, TestContext.Current.CancellationToken);
            }

            var all = string.Join("\n", logs.Lines.Where(l => l.Contains("ZaloPay create answered", StringComparison.Ordinal) || l.Contains("ZaloPay query answered", StringComparison.Ordinal)));   // the lines under test (the email stand-in logs other things)
            Assert.Contains($"Information: ZaloPay create answered for order {order.Id}: return_code 1, sub_return_code 7, message Giao dich thanh cong, sub_message sub ok", logs.Lines);
            Assert.Contains($"Information: ZaloPay query answered for order {order.Id}: return_code 3, sub_return_code -49, is_processing True, message Chua thanh toan, sub_message Don hang chua thanh toan", logs.Lines);
            Assert.DoesNotContain("secret-link", all);   // the payment link is not logged
            Assert.DoesNotContain(Options.Key1, all);
            Assert.DoesNotContain(Options.Key2, all);
            Assert.DoesNotContain("0900", all);          // nor a phone number of the buyer
        }
        finally
        {
            await TestOrders.RestoreStockAsync(fixture, stock);
        }
    }

    [Fact]
    public async Task A_payment_made_through_an_older_link_still_finds_its_order_after_a_new_link_was_made()
    {
        var stock = await StockAsync();
        try
        {
            var fake = new FakeZaloPay();
            await using var app = App(fake);
            var (visitor, location) = await CheckoutAsync(app);
            var token = TokenOf(location);
            var older = (await OrderAsync(token)).AppTransId!;
            await visitor.PageAsync(location);
            await visitor.PostAsync($"/orders/{token}/payment/start", []);   // a new link: the order now holds another id
            var order = await OrderAsync(token);
            Assert.NotEqual(older, order.AppTransId);

            var (body, _) = Callback(older, order.TotalVnd);
            Assert.Equal((1, "success"), await PostCallbackAsync(fixture.Client(app), body));

            Assert.Equal(PaymentStatus.Paid, (await OrderAsync(token)).PaymentStatus);
        }
        finally
        {
            await TestOrders.RestoreStockAsync(fixture, stock);
        }
    }

    [Fact]
    public async Task A_payment_of_another_shop_on_the_same_app_is_ignored_even_when_its_order_number_and_amount_match()
    {
        var stock = await StockAsync();
        try
        {
            var fake = new FakeZaloPay();
            await using var app = App(fake);
            var (_, location) = await CheckoutAsync(app);
            var order = await OrderAsync(TokenOf(location));
            // another shop's id has the same shape without the mark: "yymmdd_<its order>_<ms>", here with our order's number
            var foreign = $"{TodayInVietnam:yyMMdd}_{order.Id}_1700000000000";

            var (body, _) = Callback(foreign, order.TotalVnd);
            Assert.Equal((1, "success"), await PostCallbackAsync(fixture.Client(app), body));   // answered, so ZaloPay does not retry

            Assert.Equal(PaymentStatus.Pending, (await OrderAsync(order.Token)).PaymentStatus);
        }
        finally
        {
            await TestOrders.RestoreStockAsync(fixture, stock);
        }
    }

    [Fact]
    public async Task A_payment_that_arrives_after_the_order_was_cancelled_is_recorded_as_paid_and_the_admin_sees_a_refund_is_owed()
    {
        var stock = await StockAsync();
        try
        {
            var fake = new FakeZaloPay();
            await using var app = App(fake);
            var (_, location) = await CheckoutAsync(app);
            var order = await OrderAsync(TokenOf(location));
            var admin = await AdminTestKit.SignedInAsync(fixture, await AdminTestKit.CreateUserAsync(fixture), client: fixture.Client(app));
            var day = order.DeliveryDate.ToString("yyyy-MM-dd");
            await admin.PageAsync($"/admin/orders?date={day}&order={order.Id}");
            await admin.PostAsync($"/admin/orders/{order.Id}/save", new() { ["from"] = "new", ["to"] = "cancelled", ["trackingCode"] = "", ["adminNote"] = "", ["filterDate"] = day, ["filterStatus"] = "", ["filterQ"] = "" });
            Assert.Equal(OrderStatus.Cancelled, (await OrderAsync(order.Token)).Status);
            Assert.Equal(stock["tra-sen"], (await StockAsync())["tra-sen"]);   // back on the shelf

            var (body, _) = Callback(order.AppTransId!, order.TotalVnd);
            Assert.Equal((1, "success"), await PostCallbackAsync(fixture.Client(app), body));

            var late = await OrderAsync(order.Token);
            Assert.Equal((OrderStatus.Cancelled, PaymentStatus.Paid), (late.Status, late.PaymentStatus));
            var panel = await admin.PageAsync($"/admin/orders?date={day}&order={order.Id}");
            Assert.Contains("đơn đã huỷ, cần hoàn tiền cho khách", panel);
            Assert.Contains("Đã hoàn tiền cho khách</button>", panel);

            // Recording the refund: once, and only for a cancelled paid order.
            await admin.PostAsync($"/admin/orders/{order.Id}/refunded", new() { ["filterDate"] = day, ["filterStatus"] = "", ["filterQ"] = "" });
            Assert.Equal(PaymentStatus.Refunded, (await OrderAsync(order.Token)).PaymentStatus);
            var after = await admin.PageAsync($"/admin/orders?date={day}&order={order.Id}");
            Assert.DoesNotContain("Đã hoàn tiền cho khách</button>", after);
            Assert.Contains("Đã ghi nhận hoàn tiền cho đơn", after.Length > 0 ? after : "");
        }
        finally
        {
            await TestOrders.RestoreStockAsync(fixture, stock);
        }
    }

    [Fact]
    public async Task Twenty_callbacks_at_the_same_moment_mark_the_order_paid_once_and_all_are_answered_success()
    {
        var stock = await StockAsync();
        try
        {
            var fake = new FakeZaloPay();
            await using var app = App(fake);
            var (_, location) = await CheckoutAsync(app);
            var order = await OrderAsync(TokenOf(location));
            var (body, _) = Callback(order.AppTransId!, order.TotalVnd);
            var client = fixture.Client(app);

            var answers = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => PostCallbackAsync(client, body))));

            Assert.All(answers, a => Assert.Equal((1, "success"), a));
            Assert.Equal(PaymentStatus.Paid, (await OrderAsync(order.Token)).PaymentStatus);
        }
        finally
        {
            await TestOrders.RestoreStockAsync(fixture, stock);
        }
    }

    [Fact]
    public async Task The_normal_stand_in_site_answers_the_callback_with_a_refusal_and_marks_nothing()
    {
        var order = await AdminOrdersKit.OrderAsync(fixture, AdminOrdersKit.Day(), payment: PaymentStatus.Pending);
        await fixture.WithDbAsync(db => db.Orders.Where(o => o.Id == order).ExecuteUpdateAsync(s => s.SetProperty(o => o.AppTransId, "261130_1_1700000000000")));
        var total = (await AdminOrdersKit.ReloadAsync(fixture, order)).TotalVnd;

        var answer = await PostCallbackAsync(fixture.Client(), Callback("261130_1_1700000000000", total).Body);

        Assert.Equal(-1, answer.Code);
        Assert.Equal(PaymentStatus.Pending, (await AdminOrdersKit.ReloadAsync(fixture, order)).PaymentStatus);
    }

    // ---- the unpaid hold ----

    // An unpaid ZaloPay order that was placed, and its payment attempt made, this many minutes ago.
    private async Task<int> UnpaidAsync(int minutesAgo, PaymentStatus payment = PaymentStatus.Pending, PaymentMethod method = PaymentMethod.ZaloPay, int attemptMinutesAgo = -1)
    {
        var id = await AdminOrdersKit.OrderAsync(fixture, AdminOrdersKit.Day(), OrderStatus.New, method, payment);
        var placed = TestClock.Instance.GetUtcNow().AddMinutes(-minutesAgo);
        var attempt = AppTransId.New(TodayInVietnam, id, TestClock.Instance.GetUtcNow().AddMinutes(-(attemptMinutesAgo < 0 ? minutesAgo : attemptMinutesAgo)));
        await fixture.WithDbAsync(db => db.Orders.Where(o => o.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.CreatedAt, placed).SetProperty(o => o.AppTransId, method == PaymentMethod.ZaloPay ? attempt : null)));
        return id;
    }

    [Fact]
    public async Task An_order_unpaid_after_the_hold_is_cancelled_and_its_items_go_back_to_stock()
    {
        var fake = new FakeZaloPay();
        await using var app = App(fake);
        var old = await UnpaidAsync(45);
        var recent = await UnpaidAsync(10);
        var cash = await UnpaidAsync(45, PaymentStatus.Pending, PaymentMethod.CashOnDelivery);
        var paid = await UnpaidAsync(45, PaymentStatus.Paid);
        var failed = await UnpaidAsync(45, PaymentStatus.Failed);
        var before = (await StockAsync())["tra-sen"];

        await app.Services.GetRequiredService<UnpaidOrderExpiry>().RunOnceAsync(CancellationToken.None);

        Assert.Equal(OrderStatus.Cancelled, (await AdminOrdersKit.ReloadAsync(fixture, old)).Status);
        Assert.Equal(OrderStatus.Cancelled, (await AdminOrdersKit.ReloadAsync(fixture, failed)).Status);
        Assert.Equal(OrderStatus.New, (await AdminOrdersKit.ReloadAsync(fixture, recent)).Status);   // still inside the hold
        Assert.Equal(OrderStatus.New, (await AdminOrdersKit.ReloadAsync(fixture, cash)).Status);     // cash is never held
        Assert.Equal(OrderStatus.New, (await AdminOrdersKit.ReloadAsync(fixture, paid)).Status);
        Assert.True((await StockAsync())["tra-sen"] >= before + 2 * 2);   // two cancelled orders of two items each (at least: leftovers of other tests may be cancelled too)
    }

    [Fact]
    public async Task The_hold_counts_from_the_latest_attempt_so_a_new_link_at_minute_29_keeps_its_time()
    {
        var fake = new FakeZaloPay();
        await using var app = App(fake);
        var renewed = await UnpaidAsync(45, attemptMinutesAgo: 5);   // placed 45 minutes ago, a new link 5 minutes ago

        await app.Services.GetRequiredService<UnpaidOrderExpiry>().RunOnceAsync(CancellationToken.None);

        Assert.Equal(OrderStatus.New, (await AdminOrdersKit.ReloadAsync(fixture, renewed)).Status);
    }

    [Fact]
    public async Task An_order_that_zalopay_says_was_paid_is_kept_and_marked_paid_not_cancelled()
    {
        var fake = new FakeZaloPay();
        await using var app = App(fake);
        var id = await UnpaidAsync(45);
        var kept = await AdminOrdersKit.ReloadAsync(fixture, id);
        fake.OnQuery = attempt => attempt == kept.AppTransId ? new ZaloPayQueried(1, false, kept.TotalVnd, "777") : new ZaloPayQueried(2, false, 0, null);

        await app.Services.GetRequiredService<UnpaidOrderExpiry>().RunOnceAsync(CancellationToken.None);

        var order = await AdminOrdersKit.ReloadAsync(fixture, id);
        Assert.Equal((OrderStatus.New, PaymentStatus.Paid, "777"), (order.Status, order.PaymentStatus, order.ZpTransId));
    }

    [Fact]
    public async Task When_zalopay_cannot_be_asked_the_order_is_still_cancelled_after_the_hold()
    {
        var fake = new FakeZaloPay { OnQuery = _ => throw new ZaloPayUnavailableException("down") };
        await using var app = App(fake);
        var id = await UnpaidAsync(45);

        await app.Services.GetRequiredService<UnpaidOrderExpiry>().RunOnceAsync(CancellationToken.None);

        Assert.Equal(OrderStatus.Cancelled, (await AdminOrdersKit.ReloadAsync(fixture, id)).Status);
    }

    [Fact]
    public async Task The_hold_is_a_setting()
    {
        var fake = new FakeZaloPay();
        await using var app = App(fake, holdMinutes: "60");
        var fortyFive = await UnpaidAsync(45);
        var seventy = await UnpaidAsync(70);

        await app.Services.GetRequiredService<UnpaidOrderExpiry>().RunOnceAsync(CancellationToken.None);

        Assert.Equal(OrderStatus.New, (await AdminOrdersKit.ReloadAsync(fixture, fortyFive)).Status);
        Assert.Equal(OrderStatus.Cancelled, (await AdminOrdersKit.ReloadAsync(fixture, seventy)).Status);
        Assert.Equal(3600, Assert.Single(new[] { app.Services.GetRequiredService<PaymentSettings>().UnpaidHold.TotalSeconds }));

        // The 45-minute order is past the usual 30-minute hold: left open, the next app to start would cancel it and put
        // its items back, and a test counting the stock then would see two more (found 2026-12-19, when the shuffled
        // order ran the checkout test right after this one).
        await fixture.WithDbAsync(db => db.Orders.Where(o => o.Id == fortyFive).ExecuteDeleteAsync());
    }

    [Fact]
    public async Task Staff_and_the_timer_cancelling_at_the_same_moment_cancel_once_and_return_the_stock_once()
    {
        var fake = new FakeZaloPay();
        await using var app = App(fake);
        var id = await UnpaidAsync(45);
        var before = (await StockAsync())["tra-sen"];

        var tasks = Enumerable.Range(0, 6).Select(i => Task.Run(async () =>
        {
            if (i % 2 == 0)
            {
                return await app.Services.GetRequiredService<UnpaidOrderExpiry>().RunOnceAsync(CancellationToken.None) >= 0;
            }

            using var scope = app.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<AdminOrders>().SaveAsync(id, OrderStatus.New, OrderStatus.Cancelled, null, null) is StatusChange.Saved or StatusChange.Stale;
        }));
        Assert.All(await Task.WhenAll(tasks), Assert.True);

        Assert.Equal(OrderStatus.Cancelled, (await AdminOrdersKit.ReloadAsync(fixture, id)).Status);
        Assert.Equal(before + 2, (await StockAsync())["tra-sen"]);
    }

    // ---- the admin's check ----

    [Fact]
    public async Task The_admin_can_check_a_payment_again_and_the_button_shows_only_for_an_unpaid_order_with_an_attempt()
    {
        var fake = new FakeZaloPay();
        await using var app = App(fake);
        var admin = await AdminTestKit.SignedInAsync(fixture, await AdminTestKit.CreateUserAsync(fixture), client: fixture.Client(app));
        var day = AdminOrdersKit.Day();
        var unpaid = await AdminOrdersKit.OrderAsync(fixture, day, OrderStatus.New, PaymentMethod.ZaloPay, PaymentStatus.Pending);
        var noAttempt = await AdminOrdersKit.OrderAsync(fixture, day, OrderStatus.New, PaymentMethod.ZaloPay, PaymentStatus.Pending);
        var cash = await AdminOrdersKit.OrderAsync(fixture, day, OrderStatus.New, PaymentMethod.CashOnDelivery, PaymentStatus.Pending);
        var attempt = $"{TodayInVietnam:yyMMdd}_{AppTransId.Mark}{unpaid}_1700000000000";
        await fixture.WithDbAsync(db => db.Orders.Where(o => o.Id == unpaid).ExecuteUpdateAsync(s => s.SetProperty(o => o.AppTransId, attempt)));
        var total = (await AdminOrdersKit.ReloadAsync(fixture, unpaid)).TotalVnd;
        string Url(int id) => $"/admin/orders?date={day:yyyy-MM-dd}&order={id}";

        Assert.Contains("Kiểm tra lại thanh toán</button>", await admin.PageAsync(Url(unpaid)));
        Assert.DoesNotContain("Kiểm tra lại thanh toán", await admin.PageAsync(Url(noAttempt)));
        Assert.DoesNotContain("Kiểm tra lại thanh toán", await admin.PageAsync(Url(cash)));

        var form = new Dictionary<string, string> { ["filterDate"] = day.ToString("yyyy-MM-dd"), ["filterStatus"] = "", ["filterQ"] = "" };
        await admin.PostAsync($"/admin/orders/{unpaid}/reverify", new(form));
        Assert.Contains($"ZaloPay chưa báo đơn PEEK{unpaid:D6} đã được thanh toán.", await admin.PageAsync(Url(unpaid)));

        fake.OnQuery = _ => new ZaloPayQueried(1, false, total, "888");
        await admin.PostAsync($"/admin/orders/{unpaid}/reverify", new(form));
        Assert.Contains($"ZaloPay xác nhận đơn PEEK{unpaid:D6} đã được thanh toán.", await admin.PageAsync(Url(unpaid)));
        Assert.Equal((PaymentStatus.Paid, "888"), ((await AdminOrdersKit.ReloadAsync(fixture, unpaid)).PaymentStatus, (await AdminOrdersKit.ReloadAsync(fixture, unpaid)).ZpTransId));
        Assert.DoesNotContain("Kiểm tra lại thanh toán", await admin.PageAsync(Url(unpaid)));
    }

    [Fact]
    public async Task A_refund_cannot_be_recorded_for_an_order_that_is_not_cancelled_and_paid()
    {
        var fake = new FakeZaloPay();
        await using var app = App(fake);
        var admin = await AdminTestKit.SignedInAsync(fixture, await AdminTestKit.CreateUserAsync(fixture), client: fixture.Client(app));
        var day = AdminOrdersKit.Day();
        var live = await AdminOrdersKit.OrderAsync(fixture, day, OrderStatus.New, PaymentMethod.ZaloPay, PaymentStatus.Paid);
        var cancelledUnpaid = await AdminOrdersKit.OrderAsync(fixture, day, OrderStatus.Cancelled, PaymentMethod.ZaloPay, PaymentStatus.Pending);
        await admin.PageAsync($"/admin/orders?date={day:yyyy-MM-dd}");

        foreach (var id in new[] { live, cancelledUnpaid })
        {
            var before = (await AdminOrdersKit.ReloadAsync(fixture, id)).PaymentStatus;
            await admin.PostAsync($"/admin/orders/{id}/refunded", new() { ["filterDate"] = "", ["filterStatus"] = "", ["filterQ"] = "" });
            Assert.Equal(before, (await AdminOrdersKit.ReloadAsync(fixture, id)).PaymentStatus);
        }

        Assert.DoesNotContain("Đã hoàn tiền cho khách", await admin.PageAsync($"/admin/orders?date={day:yyyy-MM-dd}&order={live}"));
    }

    [Fact]
    public async Task Without_staff_sign_in_the_admin_payment_buttons_are_closed()
    {
        var visitor = new Visitor(fixture.Client());
        await visitor.PageAsync("/");

        foreach (var path in new[] { "/admin/orders/1/reverify", "/admin/orders/1/refunded" })
        {
            var response = await visitor.PostAsync(path, []);
            Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
            Assert.StartsWith("/admin/login", AdminTestKit.Where(response));
        }
    }
}
