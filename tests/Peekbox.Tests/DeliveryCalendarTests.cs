using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Peekbox.Web.Data;
using Peekbox.Web.Services;

using static Peekbox.Tests.TestDates;

namespace Peekbox.Tests;

// The delivery day as a calendar file (wave 5): the text it is made of, and the page and the address that hand it out.
public class DeliveryCalendarTests
{
    private static Order Sample(DeliveryWindow window = DeliveryWindow.Afternoon, OrderStatus status = OrderStatus.New) => new Order
    {
        Id = 12, Token = "t", Status = status, SenderName = "Nguyễn Văn A", SenderPhone = "0900000000", SenderEmail = "ten@example.com", PackagingName = "Hộp", RecipientName = "Trần Thị B", RecipientPhone = "0900111111", WardName = "Phường Bến Nghé",
        Street = "12 đường mẫu, hẻm 3; số 4", DeliveryDate = new DateOnly(2027, 1, 15), DeliveryWindow = window,
    };

    private static readonly DateTimeOffset Now = new(2026, 12, 1, 9, 30, 0, TimeSpan.FromHours(7));

    [Fact]
    public void The_event_is_the_delivery_window_on_the_delivery_day_in_utc()
    {
        var text = DeliveryCalendar.Build(Sample(DeliveryWindow.Afternoon), Now);

        Assert.StartsWith("BEGIN:VCALENDAR\r\nVERSION:2.0\r\n", text);
        Assert.EndsWith("END:VEVENT\r\nEND:VCALENDAR\r\n", text);
        Assert.Contains("\r\nUID:PEEK000012@peekbox\r\n", text);
        Assert.Contains("\r\nDTSTAMP:20261201T023000Z\r\n", text);       // 09:30 in Vietnam
        Assert.Contains("\r\nDTSTART:20270115T060000Z\r\n", text);       // 13:00 in Vietnam
        Assert.Contains("\r\nDTEND:20270115T100000Z\r\n", text);         // 17:00 in Vietnam
        Assert.DoesNotContain("\n", text.Replace("\r\n", ""));            // every line ends with CRLF
    }

    [Theory]
    [InlineData(DeliveryWindow.Morning, "20270115T010000Z", "20270115T050000Z")]
    [InlineData(DeliveryWindow.Evening, "20270115T100000Z", "20270115T140000Z")]
    public void Each_window_has_its_own_hours(DeliveryWindow window, string start, string end)
    {
        var text = DeliveryCalendar.Build(Sample(window), Now);
        Assert.Contains($"\r\nDTSTART:{start}\r\n", text);
        Assert.Contains($"\r\nDTEND:{end}\r\n", text);
    }

    [Fact]
    public void The_hours_agree_with_the_label_the_visitor_reads()
    {
        foreach (var window in DeliveryWindows.All)
        {
            var (from, to) = DeliveryWindows.Hours(window);
            var label = DeliveryWindows.Label(window);
            Assert.Contains($"{from.Hour}:{from.Minute:00}", label);
            Assert.Contains($"{to.Hour}:{to.Minute:00}", label);
        }
    }

    [Fact]
    public void Text_is_escaped_so_a_comma_or_a_semicolon_cannot_start_a_new_field()
    {
        var text = DeliveryCalendar.Build(Sample(), Now).Replace("\r\n ", "");   // unfolded

        Assert.Contains("LOCATION:12 đường mẫu\\, hẻm 3\\; số 4\\, Phường Bến Nghé\r\n", text);
        Assert.Contains("DESCRIPTION:Giao cho Trần Thị B\\, Chiều 13:00 – 17:00.\\nMã đơn hàng: PEEK000012.\r\n", text);
        Assert.Equal("a\\\\b\\;c\\,d\\ne", DeliveryCalendar.Escape("a\\b;c,d\r\ne"));
    }

    [Fact]
    public void No_line_is_longer_than_75_octets_and_a_letter_is_never_cut_in_the_middle()
    {
        var order = Sample();
        order.Street = string.Concat(Enumerable.Repeat("đường Nguyễn Thị Minh Khai ", 6));
        var text = DeliveryCalendar.Build(order, Now);

        foreach (var line in text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries))
        {
            Assert.True(Encoding.UTF8.GetByteCount(line) <= 75, line);
            Assert.DoesNotContain('�', line);
        }

        Assert.Contains(order.Street.TrimEnd(), text.Replace("\r\n ", ""));   // folded and joined again, nothing lost
    }

    [Fact]
    public void Only_an_order_with_a_delivery_still_to_come_has_a_file()
    {
        Assert.True(DeliveryCalendar.Applies(Sample(status: OrderStatus.New)));
        Assert.True(DeliveryCalendar.Applies(Sample(status: OrderStatus.Preparing)));
        Assert.True(DeliveryCalendar.Applies(Sample(status: OrderStatus.Delivering)));
        Assert.False(DeliveryCalendar.Applies(Sample(status: OrderStatus.Delivered)));
        Assert.False(DeliveryCalendar.Applies(Sample(status: OrderStatus.Cancelled)));
        Assert.Equal("peekbox-PEEK000012.ics", DeliveryCalendar.FileName(Sample()));
    }
}

[Collection(DatabaseCollection.Name)]
public class DeliveryCalendarPageTests(PeekboxFixture fixture)
{
    private Task SetAsync(string token, OrderStatus status) =>
        fixture.WithDbAsync(db => db.Orders.Where(o => o.Token == token).ExecuteUpdateAsync(s => s.SetProperty(o => o.Status, status)));

    [Fact]
    public async Task The_order_page_links_the_file_and_the_address_hands_it_out_as_a_download()
    {
        var (token, _, stock) = await TestOrders.PlaceAsync(fixture, 1, PaymentMethod.CashOnDelivery);
        try
        {
            var page = WebUtility.HtmlDecode(await fixture.Client().GetStringAsync($"/orders/{token}", TestContext.Current.CancellationToken));
            Assert.Matches($"<a class=\"order-calendar\" href=\"/orders/{token}/delivery\\.ics\" download>\\s*<svg[\\s\\S]*?</svg>\\s*Thêm vào lịch</a>", page);

            var response = await fixture.Client().GetAsync($"/orders/{token}/delivery.ics", TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("text/calendar", response.Content.Headers.ContentType!.MediaType);
            Assert.Equal("utf-8", response.Content.Headers.ContentType.CharSet);
            Assert.Equal("attachment", response.Content.Headers.ContentDisposition!.DispositionType);
            Assert.Matches(@"^peekbox-PEEK\d{6}\.ics$", response.Content.Headers.ContentDisposition.FileName!.Trim('"'));
            Assert.Equal("noindex", string.Join("", response.Headers.GetValues("X-Robots-Tag")));
            Assert.Contains("no-store", response.Headers.CacheControl!.ToString());
            var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            Assert.Contains("SUMMARY:Peekbox giao hộp quà PEEK", body);
            Assert.Contains($"DTSTART:{Delivery.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture)}T060000Z", body);   // the afternoon window, 13:00 in Vietnam
            Assert.DoesNotContain("0900111111", body);                                                                                         // no phone number leaves the page
        }
        finally
        {
            await TestOrders.RestoreStockAsync(fixture, stock);
        }
    }

    [Theory]
    [InlineData(OrderStatus.Cancelled)]
    [InlineData(OrderStatus.Delivered)]
    public async Task A_cancelled_or_delivered_order_has_no_file_and_no_link(OrderStatus status)
    {
        var (token, _, stock) = await TestOrders.PlaceAsync(fixture, 1, PaymentMethod.CashOnDelivery);
        try
        {
            await SetAsync(token, status);
            Assert.Equal(HttpStatusCode.NotFound, (await fixture.Client().GetAsync($"/orders/{token}/delivery.ics", TestContext.Current.CancellationToken)).StatusCode);
            Assert.DoesNotContain("order-calendar", await fixture.Client().GetStringAsync($"/orders/{token}", TestContext.Current.CancellationToken));
        }
        finally
        {
            await TestOrders.RestoreStockAsync(fixture, stock);
        }
    }

    [Fact]
    public async Task An_unknown_token_is_a_404()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.Client().GetAsync("/orders/nope/delivery.ics", TestContext.Current.CancellationToken)).StatusCode);
    }
}
