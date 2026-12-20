using System.Net;
using System.Text.RegularExpressions;

namespace Peekbox.Tests;

// The builder's item list as rows and the cards in the box (decisions 2026-11-17, restyled 2026-12-20). "Hộp gợi ý", the
// strip of ready hampers, was removed on 2026-12-20: step 2 links to the occasion page instead (HamperPageTests). Addresses
// and text are written out on purpose.
[Collection(DatabaseCollection.Name)]
public class BuilderRowsTests(PeekboxFixture fixture)
{
    private static readonly DateOnly Delivery = new(2027, 1, 15);

    private async Task<Visitor> SavedAsync(string budget)
    {
        var visitor = new Visitor(fixture.Client());
        var response = await visitor.PostAsync("/builder", new() { ["budget"] = budget, ["deliveryDate"] = Delivery.ToString("yyyy-MM-dd") });
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return visitor;
    }

    private static List<string> Rows(string html) =>
        Regex.Matches(html, @"<section class=""item-row"" id=""hang-([^""]+)""").Select(m => m.Groups[1].Value).ToList();

    [Fact]
    public async Task Tat_ca_shows_one_row_per_category_in_tab_order()
    {
        var visitor = await SavedAsync("500000");
        var html = await visitor.PageAsync("/builder/chon-mon");
        Assert.Equal(["banh", "tra-ca-phe", "hat-trai-cay-say", "mut-keo", "mat-ong-dac-san", "socola", "suc-khoe", "dac-san-man", "nhu-yeu-pham-tet", "do-uong", "qua-khong-an"], Rows(html));
        Assert.Contains("<span>123 món. 2 món hết hạn trước ngày giao đang được ẩn.</span>", html);
        Assert.DoesNotContain("<ul class=\"pick-grid\">", html);
        Assert.DoesNotContain("pick-more", html);   // rows are never paged

        // A row: its count, "Xem tất cả" and the end tile both open the category, the ← → for the script, the position.
        var banh = Regex.Match(html, @"<section class=""item-row"" id=""hang-banh""[\s\S]*?</section>").Value;
        Assert.Contains("Bánh <span class=\"item-row__count\">17 món</span>", banh);
        Assert.Equal(2, Regex.Matches(banh, @"href=""/builder/chon-mon\?category=banh#chon-mon""").Count);
        Assert.Contains("Xem tất cả Bánh", banh);
        Assert.Contains("<div class=\"row-buttons\" hidden>", banh);
        Assert.Contains("aria-label=\"Bánh: món trước\"", banh);
        Assert.Equal(17, Regex.Matches(banh, @"<li class=""item-card pick-card").Count);
        Assert.Contains("id=\"vuot-hint\" hidden>Vuốt sang trái để xem thêm món trong mỗi danh mục</p>", html);
    }

    // Rows only for "Tất cả" as it opens; a category, a search, another order or a ticked price, brand or origin shows the
    // grid. "Vừa ngân sách" and "Còn hạn khi giao" keep the rows (user 2026-12-20, Q10: "new filters go to grid").
    [Theory]
    [InlineData("?category=banh", false)]
    [InlineData("?q=tra", false)]
    [InlineData("?sort=price-asc", false)]
    [InlineData("?price=under-100k", false)]
    [InlineData("?brand=Tr%C3%A0%20Hi%C3%AAn%20X%C6%B0a", false)]
    [InlineData("?origin=L%C3%A2m%20%C4%90%E1%BB%93ng", false)]
    [InlineData("?fit=true", true)]
    [InlineData("?inDate=false", true)]
    public async Task Which_lists_are_rows_and_which_are_a_grid(string query, bool rows)
    {
        var visitor = await SavedAsync("500000");
        var page = await visitor.PageAsync("/builder/chon-mon" + query);
        Assert.Equal(rows, Rows(page).Count > 0);
        Assert.Equal(!rows, page.Contains("<ul class=\"pick-grid\">"));
    }

    [Fact]
    public async Task A_card_in_the_box_is_marked_and_its_row_counts_it()
    {
        var visitor = await SavedAsync("500000");
        await visitor.PostAsync("/builder/quantity", new() { ["slug"] = "tra-sen", ["quantity"] = "1" });
        var html = await visitor.PageAsync("/builder/chon-mon");

        var card = Regex.Match(html, @"<li class=""item-card pick-card[^""]*"" id=""mon-tra-sen"">[\s\S]*?</li>").Value;
        Assert.Contains("item-card--in-box", card);
        Assert.Contains("<span class=\"qty__count\">1</span>", card);   // − 1 + takes the place of "+ Thêm"
        Assert.DoesNotContain("item-card--in-box", Regex.Match(html, @"<li class=""item-card pick-card[^""]*"" id=""mon-tra-o-long"">").Value);
        Assert.Contains("<span class=\"item-row__in-box\">✓ 1 trong hộp</span>", Regex.Match(html, @"id=""hang-tra-ca-phe-ten"">[\s\S]*?</h3>").Value);
    }

    // An old address of the strip (?dip=…, #goi-y) still opens step 2, without a strip.
    [Fact]
    public async Task The_strip_of_ready_hampers_is_gone_and_its_old_address_still_opens_the_items()
    {
        var visitor = await SavedAsync("500000");
        var response = await visitor.GetAsync("/builder/chon-mon?dip=20-11");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await visitor.TextAsync(response);
        Assert.DoesNotContain("class=\"suggest", html);
        Assert.DoesNotContain("id=\"goi-y\"", html);
        Assert.Equal(11, Rows(html).Count);
    }
}
