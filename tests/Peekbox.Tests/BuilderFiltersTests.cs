using System.Net;
using System.Text.RegularExpressions;

namespace Peekbox.Tests;

// Step 2's three filters ("Khoảng giá", "Thương hiệu", "Xuất xứ") with their counts, and the grid's pages of 24
// (decisions 2026-12-20). Delivery 15/01/2027: 123 seed items are in date. The counts are written out, worked out from
// content/data/products.json by hand, not with the app's rule.
[Collection(DatabaseCollection.Name)]
public class BuilderFiltersTests(PeekboxFixture fixture)
{
    private static readonly DateOnly Delivery = new(2027, 1, 15);

    private async Task<Visitor> SavedAsync()
    {
        var visitor = new Visitor(fixture.Client());
        var response = await visitor.PostAsync("/builder", new() { ["budget"] = "5000000", ["deliveryDate"] = Delivery.ToString("yyyy-MM-dd") });
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return visitor;
    }

    // The values of one filter in its drop-down, as "name count".
    private static List<string> Values(string html, string field) =>
        Regex.Matches(Regex.Match(html, $@"<details class=""facet"" id=""loc-{field}""[\s\S]*?</details>").Value,
                @"<span class=""facet-list__name"">([^<]*)</span> <span class=""facet-list__count"">(\d+)</span>")
            .Select(m => $"{m.Groups[1].Value} {m.Groups[2].Value}").ToList();

    private static int Cards(string html) => Regex.Matches(html, @"<li class=""item-card pick-card").Count;

    private static string Count(string html) => Regex.Match(html, @"<div class=""items__count""> <span>([^<]*)</span>").Groups[1].Value;

    [Fact]
    public async Task Each_filter_lists_its_values_with_how_many_items_ticking_them_would_show()
    {
        var html = await (await SavedAsync()).PageAsync("/builder/chon-mon");

        Assert.Equal(["Dưới 100 nghìn 49", "100 – dưới 200 nghìn 46", "200 – dưới 500 nghìn 21", "Từ 500 nghìn 7"], Values(html, "price"));
        Assert.Equal(25, Values(html, "brand").Count);
        Assert.Contains("Trà Hiên Xưa 11", Values(html, "brand"));
        Assert.Equal(35, Values(html, "origin").Count);
        Assert.Contains("Lâm Đồng 17", Values(html, "origin"));
        Assert.Contains("<span>Thương hiệu</span>", html);   // nothing ticked: no number on the button
    }

    // Ticking a brand narrows the other filters' counts but not its own (the mockup's rule): the visitor sees what a
    // second brand would add. A price range with no item left disappears.
    [Fact]
    public async Task A_ticked_brand_narrows_the_other_counts_and_the_list()
    {
        var html = await (await SavedAsync()).PageAsync("/builder/chon-mon?brand=Tr%C3%A0+Hi%C3%AAn+X%C6%B0a");

        Assert.Equal(11, Cards(html));
        Assert.Equal("11 món.", Count(html));
        Assert.Equal(["Dưới 100 nghìn 6", "100 – dưới 200 nghìn 4", "200 – dưới 500 nghìn 1"], Values(html, "price"));
        Assert.Contains("Hạt Nhà Rang 9", Values(html, "brand"));
        Assert.Contains("Lâm Đồng 6", Values(html, "origin"));
        Assert.Contains("<summary class=\"filter-chip facet__summary is-on\"> <span>Thương hiệu (1)</span>", html);
        // The ticked value, as a link that takes it off.
        Assert.Contains("<a class=\"items__pick\" href=\"/builder/chon-mon#chon-mon\" aria-label=\"Bỏ lọc Trà Hiên Xưa\">Trà Hiên Xưa <span aria-hidden=\"true\">✕</span></a>", html);
    }

    // Two brands add up (this one or that one); a brand and an origin narrow each other.
    [Fact]
    public async Task Values_of_one_filter_add_up_and_two_filters_narrow_each_other()
    {
        var visitor = await SavedAsync();
        const string two = "/builder/chon-mon?brand=Tr%C3%A0+Hi%C3%AAn+X%C6%B0a&brand=N%E1%BA%AFng+V%C6%B0%E1%BB%9Dn";

        Assert.Equal(19, Cards(await visitor.PageAsync(two)));                                 // 11 + 8
        Assert.Equal(9, Cards(await visitor.PageAsync(two + "&origin=L%C3%A2m+%C4%90%E1%BB%93ng")));   // 6 + 3 from Lâm Đồng
    }

    // Hạt Nhà Rang has nothing from Thái Nguyên: no item, and both ticks stay listed (with 0) so they can be taken off.
    [Fact]
    public async Task Ticks_that_leave_nothing_stay_listed_so_they_can_be_taken_off()
    {
        var html = await (await SavedAsync()).PageAsync("/builder/chon-mon?brand=H%E1%BA%A1t+Nh%C3%A0+Rang&origin=Th%C3%A1i+Nguy%C3%AAn");

        Assert.Equal(0, Cards(html));
        Assert.Contains("<div class=\"no-match\">", html);
        Assert.Contains("Hạt Nhà Rang 0", Values(html, "brand"));
        Assert.Contains("Thái Nguyên 0", Values(html, "origin"));
        Assert.Contains("checked=\"checked\"", Regex.Match(html, @"<details class=""facet"" id=""loc-origin""[\s\S]*?</details>").Value);
    }

    // A value that does not exist (an old link, a typo) is ignored, never an error: the plain list, as rows.
    [Fact]
    public async Task An_unknown_value_is_ignored()
    {
        var html = await (await SavedAsync()).PageAsync("/builder/chon-mon?brand=Khong+co&price=free&origin=");

        Assert.Equal("123 món. 2 món hết hạn trước ngày giao đang được ẩn.", Count(html));
        Assert.Contains("<section class=\"item-row\"", html);
        Assert.DoesNotContain("class=\"items__pick\"", html);
    }

    // ---------- Pages of 24 ----------

    // 27 gifts: 24, then "Xem thêm 3 món", which asks for 48 and lands on the first new card.
    [Fact]
    public async Task A_grid_shows_24_and_Xem_them_brings_the_rest_and_lands_on_the_first_new_card()
    {
        var visitor = await SavedAsync();
        var first = await visitor.PageAsync("/builder/chon-mon?category=qua-khong-an");
        Assert.Equal(24, Cards(first));
        Assert.Equal("Hiện 24 trong 27 món.", Count(first));
        var more = Regex.Match(first, @"<div class=""pick-more""> <a class=""btn btn--outline"" href=""([^""]*)"">Xem thêm 3 món</a>");
        Assert.True(more.Success, "no Xem thêm 3 món");
        Assert.StartsWith("/builder/chon-mon?category=qua-khong-an&n=48#mon-", more.Groups[1].Value);

        var all = await visitor.PageAsync(more.Groups[1].Value.Split('#')[0]);
        Assert.Equal(27, Cards(all));
        Assert.Equal("27 món.", Count(all));
        Assert.DoesNotContain("pick-more", all);
        // The anchor is the 25th card: the first the visitor had not seen.
        var ids = Regex.Matches(all, @"<li class=""item-card pick-card[^""]*"" id=""([^""]+)""").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal("#" + ids[24], "#" + more.Groups[1].Value.Split('#')[1]);
    }

    [Theory]
    [InlineData("", 24, "Hiện 24 trong 123 món. 2 món hết hạn trước ngày giao đang được ẩn.", "Xem thêm 24 món")]
    [InlineData("&n=120", 120, "Hiện 120 trong 123 món. 2 món hết hạn trước ngày giao đang được ẩn.", "Xem thêm 3 món")]
    [InlineData("&n=30", 48, "Hiện 48 trong 123 món. 2 món hết hạn trước ngày giao đang được ẩn.", "Xem thêm 24 món")]
    [InlineData("&n=9999", 123, "123 món. 2 món hết hạn trước ngày giao đang được ẩn.", null)]
    [InlineData("&n=0", 24, "Hiện 24 trong 123 món. 2 món hết hạn trước ngày giao đang được ẩn.", "Xem thêm 24 món")]
    [InlineData("&n=-24", 24, "Hiện 24 trong 123 món. 2 món hết hạn trước ngày giao đang được ẩn.", "Xem thêm 24 món")]
    public async Task The_address_says_how_many_cards_show(string n, int cards, string count, string? more)
    {
        var html = await (await SavedAsync()).PageAsync("/builder/chon-mon?sort=name" + n);

        Assert.Equal(cards, Cards(html));
        Assert.Equal(count, Count(html));
        if (more is null)
        {
            Assert.DoesNotContain("pick-more", html);
        }
        else
        {
            Assert.Contains($">{more}</a>", html);
        }
    }

    // A number that is not one is refused like any value that cannot be read (decisions.md, 2026-11-21).
    [Fact]
    public async Task A_page_size_that_is_not_a_number_is_a_400()
    {
        var visitor = await SavedAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await visitor.GetAsync("/builder/chon-mon?n=abc")).StatusCode);
    }

    // "+ Thêm" on card 30 of 48 comes back to the same 48 cards, the same order and the same ticks; a filter change
    // starts again at one page.
    [Fact]
    public async Task Them_comes_back_to_the_same_list_and_as_many_cards_and_a_tick_starts_again_at_one_page()
    {
        var visitor = await SavedAsync();
        var html = await visitor.PageAsync("/builder/chon-mon?sort=name&price=under-100k&n=48");
        Assert.Equal(48, Cards(html));
        Assert.Contains("action=\"/builder/quantity?sort=name&price=under-100k&n=48\"", html);

        var response = await visitor.PostAsync("/builder/quantity?sort=name&price=under-100k&n=48", new() { ["slug"] = "keo-dua", ["quantity"] = "1" });
        Assert.Equal("/builder/chon-mon?sort=name&price=under-100k&n=48#mon-keo-dua", response.Headers.Location?.OriginalString);

        // The other filters' values and the tabs drop n.
        Assert.Contains("href=\"/builder/chon-mon?category=banh&sort=name&price=under-100k#chon-mon\"", html);
        Assert.Contains("aria-label=\"Bỏ lọc Dưới 100 nghìn\"", html);
        Assert.Contains("<a class=\"items__pick\" href=\"/builder/chon-mon?sort=name#chon-mon\"", html);
    }
}
