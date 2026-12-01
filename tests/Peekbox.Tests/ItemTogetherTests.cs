using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Peekbox.Web.Data;
using Peekbox.Web.Services;

namespace Peekbox.Tests;

// "Hay đi cùng" on the item page (wave 5, F65): up to four other items of the same category, closest in price first, with the
// builder's card and add control. Budget 500.000đ, delivery 15/01/2027. The page is Trà sen (180.000đ, Trà và cà phê).
[Collection(DatabaseCollection.Name)]
public class ItemTogetherTests(PeekboxFixture fixture)
{
    private static readonly DateOnly Delivery = new(2027, 1, 15);

    private sealed class Visitor(HttpClient client, string? hamperToken)
    {
        private string _antiForgeryCookie = "";
        private string _formToken = "";

        public string? HamperToken => hamperToken;

        public async Task<string> PageAsync(string slug = "tra-sen")
        {
            var response = await SendAsync(new HttpRequestMessage(HttpMethod.Get, "/items/" + slug));
            var raw = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == HttpStatusCode.OK, raw[..Math.Min(raw.Length, 1500)]);
            if (response.Headers.TryGetValues("Set-Cookie", out var cookies))
            {
                _antiForgeryCookie = cookies.FirstOrDefault(c => c.Contains("Antiforgery", StringComparison.Ordinal))?.Split(';')[0] ?? _antiForgeryCookie;
            }

            _formToken = Regex.Match(raw, @"name=""__RequestVerificationToken"" type=""hidden"" value=""([^""]+)""").Groups[1].Value;
            return WebUtility.HtmlDecode(Regex.Replace(raw, @"\s+", " "));
        }

        public Task<HttpResponseMessage> PostAsync(string action, string slug, int quantity) => SendAsync(new HttpRequestMessage(HttpMethod.Post, action)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["slug"] = slug,
                ["quantity"] = quantity.ToString(CultureInfo.InvariantCulture),
                ["__RequestVerificationToken"] = _formToken,
            }),
        });

        private Task<HttpResponseMessage> SendAsync(HttpRequestMessage request)
        {
            var cookies = new[] { hamperToken is null ? "" : $"{HamperCookie.Name}={hamperToken}", _antiForgeryCookie }.Where(c => c.Length > 0).ToList();
            if (cookies.Count > 0)
            {
                request.Headers.Add("Cookie", string.Join("; ", cookies));
            }

            return client.SendAsync(request);
        }
    }

    private async Task<Visitor> VisitorAsync(DateOnly delivery)
    {
        var token = Guid.NewGuid().ToString("N");
        await fixture.WithDbAsync(db =>
        {
            db.Hampers.Add(new Hamper { Token = token, BudgetVnd = 500_000, DeliveryDate = delivery, CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow });
            return db.SaveChangesAsync();
        });
        return new Visitor(fixture.Client(), token);
    }

    // The cards of the section, in the order shown.
    private static List<string> Shown(string html)
    {
        var section = Regex.Match(html, @"<section class=""card item-together""[\s\S]*?</section>").Value;
        return Regex.Matches(section, @"<li class=""card item-card[^""]*"" id=""mon-([^""]+)""").Select(m => m.Groups[1].Value).ToList();
    }

    [Fact]
    public async Task The_page_shows_four_other_items_of_the_category_closest_in_price_first()
    {
        var html = await (await VisitorAsync(Delivery)).PageAsync();

        var shown = Shown(html);
        Assert.Equal(4, shown.Count);
        Assert.DoesNotContain("tra-sen", shown);
        Assert.Contains("<h2 class=\"item-about__title\" id=\"hay-di-cung-title\">Hay đi cùng</h2>", html);

        var prices = await fixture.WithDbAsync(db => db.Products.AsNoTracking().Where(p => p.CategoryId == "tra-ca-phe")
            .ToDictionaryAsync(p => p.Slug, p => p.PriceVnd));
        Assert.All(shown, slug => Assert.True(prices.ContainsKey(slug), $"{slug} is not in the category"));
        var distances = shown.Select(s => Math.Abs(prices[s] - prices["tra-sen"])).ToList();
        Assert.Equal(distances.OrderBy(d => d), distances);
        var nearest = prices.Where(p => p.Key != "tra-sen").Select(p => Math.Abs(p.Value - 180_000)).OrderBy(d => d).Take(4);
        Assert.Equal(nearest, distances.OrderBy(d => d));
    }

    [Fact]
    public async Task Without_a_saved_budget_and_date_there_is_no_section()
    {
        var html = await new Visitor(fixture.Client(), null).PageAsync();

        Assert.DoesNotContain("item-together", html);
        Assert.DoesNotContain("Hay đi cùng", html);
    }

    [Fact]
    public async Task A_sold_out_item_and_one_that_is_not_in_date_are_left_out()
    {
        var nearest = Shown(await (await VisitorAsync(Delivery)).PageAsync());
        var soldOut = nearest[0];
        var tooEarly = nearest[1];
        var (stock, expiry) = await fixture.WithDbAsync(async db =>
        {
            var a = await db.Products.SingleAsync(p => p.Slug == soldOut);
            var b = await db.Products.SingleAsync(p => p.Slug == tooEarly);
            var before = (a.Stock, b.ExpiryDate);
            a.Stock = 0;
            b.ExpiryDate = Delivery.AddDays(1);
            await db.SaveChangesAsync();
            return before;
        });
        try
        {
            var shown = Shown(await (await VisitorAsync(Delivery)).PageAsync());

            Assert.Equal(4, shown.Count);                 // the next ones took their place
            Assert.DoesNotContain(soldOut, shown);
            Assert.DoesNotContain(tooEarly, shown);
        }
        finally
        {
            await fixture.WithDbAsync(async db =>
            {
                await db.Products.Where(p => p.Slug == soldOut).ExecuteUpdateAsync(s => s.SetProperty(p => p.Stock, stock));
                return await db.Products.Where(p => p.Slug == tooEarly).ExecuteUpdateAsync(s => s.SetProperty(p => p.ExpiryDate, expiry));
            });
        }
    }

    [Fact]
    public async Task The_add_form_of_a_related_item_sends_the_visitor_back_to_this_page_at_the_section()
    {
        var visitor = await VisitorAsync(Delivery);
        var html = await visitor.PageAsync();
        var other = Shown(html)[0];

        Assert.Contains("action=\"/builder/quantity?from=item&on=tra-sen\"", html);
        var response = await visitor.PostAsync("/builder/quantity?from=item&on=tra-sen", other, 1);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/items/tra-sen#hay-di-cung", response.Headers.Location!.OriginalString);
        var lines = await fixture.WithDbAsync(db => db.HamperItems.Where(l => l.Hamper!.Token == visitor.HamperToken).Select(l => new { l.Product!.Slug, l.Quantity }).ToListAsync());
        Assert.Equal([(other, 1)], lines.Select(l => (l.Slug, l.Quantity)));
    }

    [Theory]
    [InlineData("khong-co-mon-nay")]
    [InlineData("//example.com")]
    [InlineData("https://example.com/")]
    public async Task A_page_to_come_back_to_that_is_not_an_item_is_ignored(string on)
    {
        var visitor = await VisitorAsync(Delivery);
        var other = Shown(await visitor.PageAsync())[0];

        var response = await visitor.PostAsync("/builder/quantity?from=item&on=" + Uri.EscapeDataString(on), other, 1);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal($"/items/{other}#them", response.Headers.Location!.OriginalString);   // as before this section
    }
}
