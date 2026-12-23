using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Peekbox.Web.Data;
using Peekbox.Web.Services;

using static Peekbox.Tests.TestDates;

namespace Peekbox.Tests;

// The suggestion list under the search field of step 2 (F17): the server renders it hidden inside the page it already
// answers a search with, and builder.ts shows it. The expected names are written out from the seed items.
[Collection(DatabaseCollection.Name)]
public class SearchSuggestTests(PeekboxFixture fixture)
{
    // Delivery 15/01/2027: Bánh quy bơ (10/01/2027) is out of date.
    private static readonly DateOnly Delivery = new(2027, 1, 15);

    private async Task<string> PageAsync(string query)
    {
        var token = Guid.NewGuid().ToString("N");
        await fixture.WithDbAsync(db =>
        {
            db.Hampers.Add(new Hamper { Token = token, BudgetVnd = 500_000, DeliveryDate = Delivery, CreatedAt = TestClock.Instance.GetUtcNow(), UpdatedAt = TestClock.Instance.GetUtcNow() });
            return db.SaveChangesAsync();
        });
        var client = fixture.Factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        var request = new HttpRequestMessage(HttpMethod.Get, "/builder/chon-mon" + query);
        request.Headers.Add("Cookie", $"{HamperCookie.Name}={token}");
        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    // The suggestion list's own markup, or "" when the page has none.
    private static string Suggestions(string html) =>
        Regex.Match(html, @"<div class=""sug-box"" id=""goi-y"".*?</button>\s*</div>", RegexOptions.Singleline).Value;

    private static List<(string Href, string Name)> Rows(string html) =>
        Regex.Matches(Suggestions(html), @"<a class=""sug-box__row"" href=""([^""]*)"">\s*<span>([^<]*)</span>")
            .Select(m => (Uri.UnescapeDataString(m.Groups[1].Value), m.Groups[2].Value)).ToList();

    private static List<string> Items(string html) => Rows(html).Where(r => !r.Href.Contains("category=")).Select(r => r.Name).ToList();

    private static List<string> Categories(string html) => Rows(html).Where(r => r.Href.Contains("category=")).Select(r => r.Name).ToList();

    [Fact]
    public async Task Accents_are_ignored_five_items_at_most_and_the_list_waits_hidden_for_the_script()
    {
        var html = await PageAsync("?q=banh");

        Assert.Equal(["Bánh quy yến mạch", "Bánh pía mini", "Bánh gừng", "Bánh đậu xanh", "Bánh quy bơ hộp thiếc"], Items(html));
        Assert.Equal(2, Categories(html).Count);
        Assert.StartsWith(@"<div class=""sug-box"" id=""goi-y"" hidden aria-label=""Gợi ý tìm kiếm"" data-say=""7 gợi ý, bấm mũi tên xuống để chọn."">", Suggestions(html));
        Assert.Matches(@"<span>Bánh gừng</span>\s*<span class=""sug-box__price"">[0-9.]+đ</span>", Suggestions(html));
        Assert.Matches(@"<button type=""button"" class=""sug-box__more"" tabindex=""-1"" aria-hidden=""true"" hidden>\s*Xem thêm gợi ý", Suggestions(html));
    }

    [Fact]
    public async Task An_item_past_its_date_is_suggested_only_when_the_list_shows_it()
    {
        Assert.Equal("Bánh quy bơ", Items(await PageAsync("?q=banh&inDate=false"))[0]);
    }

    [Fact]
    public async Task Names_that_start_with_the_words_come_first()
    {
        // "Bánh trung thu dẻo trà xanh" holds the words too and comes earlier in the catalogue.
        var names = Items(await PageAsync("?q=tra"));

        Assert.Equal(5, names.Count);
        Assert.All(names, n => Assert.StartsWith("Tr", n));
    }

    [Theory]
    [InlineData("?q=gung")]
    [InlineData("?q=gung&category=banh")]
    public async Task The_open_tab_is_ignored_and_the_categories_are_those_of_the_matches(string query)
    {
        var html = await PageAsync(query);

        Assert.Equal(["Bánh gừng", "Bánh quy gừng Giáng sinh", "Kẹo gừng", "Mứt gừng", "Trà gừng mật ong"], Items(html).Order(StringComparer.Ordinal));
        Assert.Equal(["Bánh", "Trà và cà phê", "Mứt và kẹo"], Categories(html));
    }

    [Fact]
    public async Task No_more_than_three_categories() => Assert.Equal(3, Categories(await PageAsync("?q=an")).Count);

    [Theory]
    [InlineData("?q=b")]        // one letter matches almost everything
    [InlineData("?q=hue")]      // only a brand or an origin: the list filters, the suggestions name items
    [InlineData("?q=%25%25")]   // % typed by the visitor is a plain letter
    [InlineData("?q=__")]
    [InlineData("")]
    public async Task Nothing_to_suggest_renders_nothing(string query) => Assert.DoesNotContain("goi-y", await PageAsync(query));

    [Fact]
    public async Task An_item_link_searches_its_full_name_in_all_items_and_a_category_link_empties_the_search()
    {
        var rows = Rows(await PageAsync("?q=gung&category=banh&sort=price-desc&fit=true&origin=Huế&inDate=false"));

        Assert.Equal("/builder/chon-mon?q=Mứt gừng&sort=price-desc&inDate=false#chon-mon", rows.Single(r => r.Name == "Mứt gừng").Href);
        Assert.Equal("/builder/chon-mon?category=mut-keo&sort=price-desc&inDate=false&fit=true&origin=Huế#chon-mon", rows.Single(r => r.Name == "Mứt và kẹo").Href);
    }
}
