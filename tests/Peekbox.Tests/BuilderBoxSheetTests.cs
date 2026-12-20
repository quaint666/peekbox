using System.Net;
using System.Text.RegularExpressions;

namespace Peekbox.Tests;

// "Hộp của bạn" as the phone's sheet, its count, "Vừa ngân sách" and "Bạn đang sửa Hộp …" (decisions 2026-11-17; the slip of
// the 2026-12-20 redesign has no thumbnails, as in the mockup). Text and addresses are written out on purpose.
[Collection(DatabaseCollection.Name)]
public class BuilderBoxSheetTests(PeekboxFixture fixture)
{
    private static readonly DateOnly Delivery = new(2027, 1, 15);

    private async Task<Visitor> SavedAsync(string budget, params string[] slugs)
    {
        var visitor = new Visitor(fixture.Client());
        Assert.Equal(HttpStatusCode.Redirect, (await visitor.PostAsync("/builder", new() { ["budget"] = budget, ["deliveryDate"] = Delivery.ToString("yyyy-MM-dd") })).StatusCode);
        foreach (var slug in slugs)
        {
            await visitor.PostAsync("/builder/quantity", new() { ["slug"] = slug, ["quantity"] = "1" });
        }

        return visitor;
    }

    private static string Panel(string html) => Regex.Match(html, @"<aside class=""box-panel""[\s\S]*?</aside>").Value;

    [Fact]
    public async Task The_panel_is_a_popover_that_the_bar_opens_and_it_has_a_close_button()
    {
        var html = await (await SavedAsync("500000", "tra-sen", "hat-macca")).PageAsync("/builder/chon-mon");
        Assert.Contains("<aside class=\"box-panel\" id=\"hop-cua-ban\" aria-labelledby=\"box-title\" popover>", html);
        Assert.Contains("<button type=\"button\" class=\"btn btn--primary box-bar__open\" popovertarget=\"hop-cua-ban\">Xem hộp</button>", html);
        Assert.Contains("popovertarget=\"hop-cua-ban\" popovertargetaction=\"hide\" aria-label=\"Đóng\"", Panel(html));
    }

    [Fact]
    public async Task The_panel_counts_the_items_and_the_bar_sums_them_up_in_one_line()
    {
        var html = await (await SavedAsync("500000", "tra-sen", "hat-macca")).PageAsync("/builder/chon-mon");
        var panel = Panel(html);
        Assert.Contains("<span>Hộp của bạn</span><span class=\"box-panel__count\"> · 2 món</span></h2>", panel);
        Assert.Contains("<li class=\"box-line\" id=\"hop-tra-sen\">", panel);
        Assert.Contains("<li class=\"box-line\" id=\"hop-hat-macca\">", panel);
        // The phone's bar: the count and what is left, and the total (180.000 + 190.000).
        Assert.Matches(@"<p class=""box-bar__sums"">\s*<span>Trong hộp: 2 món, còn 130\.000đ</span>\s*<strong class=""box-bar__total"">370\.000đ</strong>", html);
        // The toast is there for the script, hidden, and kept from screen readers (they hear the status).
        Assert.Contains("<p class=\"box-toast\" id=\"box-toast\" aria-hidden=\"true\" popover=\"manual\"></p>", html);
        // The undo card after a removal: also a manual popover, but not hidden from screen readers since it holds a button.
        Assert.Contains("<div class=\"box-toast box-undo\" id=\"box-undo\" popover=\"manual\">", html);
        Assert.Contains("<button type=\"button\" class=\"btn btn--outline box-undo__button\">Hoàn tác</button>", System.Net.WebUtility.HtmlDecode(html));
        Assert.DoesNotContain("id=\"box-undo\" aria-hidden", html);
        // An empty box: no count and no "Xóa hộp"; "Xem hộp" still opens the slip, which says how to start.
        var empty = await (await SavedAsync("500000")).PageAsync("/builder/chon-mon");
        Assert.Contains("<h2 class=\"box-panel__title\" id=\"box-title\"><span>Hộp của bạn</span></h2>", empty);
        Assert.DoesNotContain("box-panel__clear", empty);
        Assert.Contains("Trong hộp: 0 món, còn 500.000đ", empty);
    }

    // "Vừa ngân sách": only the items that cost no more than what is left (320.000đ after Trà sen in 500.000đ).
    [Fact]
    public async Task Vua_ngan_sach_shows_only_what_fits_what_is_left_and_the_list_keeps_it()
    {
        var visitor = await SavedAsync("500000", "tra-sen");
        var html = await visitor.PageAsync("/builder/chon-mon?fit=true&category=tra-ca-phe");
        Assert.Contains("<input type=\"checkbox\" id=\"fit-budget\" name=\"fit\" value=\"true\" checked=\"checked\">", html);
        Assert.Contains("Còn <strong>320.000đ</strong> để chọn thêm món", Panel(html));   // the amount it uses, on the slip
        var names = Regex.Matches(html, @"<a class=""item-card__link""[^>]*>([^<]+)</a>").Select(m => m.Groups[1].Value).ToList();
        Assert.Contains("Trà sen", names);                      // 180.000đ
        Assert.Contains("Cà phê Arabica Cầu Đất", names);       // 180.000đ
        Assert.DoesNotContain("Trà ô long hộp gỗ", names);      // 450.000đ
        Assert.DoesNotContain("Cà phê chồn", names);            // 650.000đ

        // The tabs and the add forms keep it.
        Assert.Contains("href=\"/builder/chon-mon?category=socola&fit=true#chon-mon\"", html);
        Assert.Contains("action=\"/builder/quantity?category=tra-ca-phe&fit=true\"", html);
        var response = await visitor.PostAsync("/builder/quantity?category=tra-ca-phe&fit=true", new() { ["slug"] = "tra-lai", ["quantity"] = "1", ["category"] = "tra-ca-phe", ["fit"] = "true" });
        Assert.Equal("/builder/chon-mon?category=tra-ca-phe&fit=true#mon-tra-lai", response.Headers.Location?.OriginalString);

        // Without it, the 450.000đ tea is listed.
        Assert.Contains("Trà ô long hộp gỗ", await visitor.PageAsync("/builder/chon-mon?category=tra-ca-phe"));
    }

    [Fact]
    public async Task Ban_dang_sua_names_the_ready_hamper_until_the_box_is_emptied()
    {
        var visitor = await SavedAsync("500000");
        await visitor.PostAsync("/dip/dung-hop", new() { ["slug"] = "sum-vay", ["from"] = "tet" });
        const string note = "<p class=\"box-panel__from\">Bạn đang sửa <strong>Hộp Sum Vầy</strong>. Đổi món tùy ý; hạn dùng vẫn được kiểm tra.</p>";
        Assert.Contains(note, await visitor.PageAsync("/builder/chon-mon"));

        // Changing an item keeps it; taking every item out forgets it, and a new item does not bring it back.
        await visitor.PostAsync("/builder/quantity", new() { ["slug"] = "tra-sen", ["quantity"] = "2" });
        Assert.Contains(note, await visitor.PageAsync("/builder/chon-mon"));
        foreach (var slug in new[] { "tra-sen", "hat-dieu-rang-muoi", "mut-gung" })
        {
            await visitor.PostAsync("/builder/quantity", new() { ["slug"] = slug, ["quantity"] = "0" });
        }

        await visitor.PostAsync("/builder/quantity", new() { ["slug"] = "tra-lai", ["quantity"] = "1" });
        Assert.DoesNotContain("box-panel__from", await visitor.PageAsync("/builder/chon-mon"));
    }

    [Fact]
    public async Task Xoa_hop_in_the_cart_also_forgets_the_ready_hamper()
    {
        var visitor = await SavedAsync("500000");
        await visitor.PostAsync("/dip/dung-hop", new() { ["slug"] = "sum-vay", ["from"] = "tet" });
        await visitor.PageAsync("/cart");
        await visitor.PostAsync("/cart/clear", new());
        await visitor.PostAsync("/builder/quantity", new() { ["slug"] = "tra-lai", ["quantity"] = "1" });
        Assert.DoesNotContain("box-panel__from", await visitor.PageAsync("/builder/chon-mon"));
    }
}
