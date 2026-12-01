using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Peekbox.Web.Data;
using Peekbox.Web.Security.Admin;
using Peekbox.Web.Services;

namespace Peekbox.Tests;

// The items screen (F58): the list and its filters, and the edit form. Staff change the stock only (the server ignores their other
// boxes); the stock is written only if it is still what the form was opened with, and the parallel test fires real simultaneous saves.
[Collection(DatabaseCollection.Name)]
public class AdminItemsTests(PeekboxFixture fixture) : IAsyncLifetime
{
    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    // The items a test made for itself go with the test: the catalogue tests count every item in the shared database.
    public async ValueTask DisposeAsync() => await AdminTestKit.DeleteTestProductsAsync(fixture);

    private async Task<Visitor> SignedInAsync(string role) =>
        await AdminTestKit.SignedInAsync(fixture, await AdminTestKit.CreateUserAsync(fixture, role));

    // An item of the test's own (other tests count the real catalogue's stock), with a name nobody else has.
    private async Task<(int Id, string Name)> ItemAsync(int stock = 10, long price = 100_000, DateOnly? expiry = null)
    {
        var name = "Món thử " + Guid.NewGuid().ToString("N")[..8];
        var id = await fixture.WithDbAsync(async db =>
        {
            var category = await db.Categories.AsNoTracking().OrderBy(c => c.SortOrder).FirstAsync();
            var product = new Product
            {
                Slug = "zz-test-" + Guid.NewGuid().ToString("N")[..12], CategoryId = category.Id, Name = name, Brand = "Hãng thử", Origin = "Việt Nam",
                WeightGrams = 200, ExpiryDate = expiry, PriceVnd = price, Stock = stock, Description = "Mô tả thử.", ImagePath = "/images/x.webp",
            };
            db.Products.Add(product);
            await db.SaveChangesAsync();
            return product.Id;
        });
        return (id, name);
    }

    private static Dictionary<string, string> Form(int stockWas, string stock, string name = "Tên mới", string price = "120000", string expiry = "", string weight = "250") => new()
    {
        ["name"] = name, ["brand"] = "Hãng mới", ["origin"] = "Nhật Bản", ["weight"] = weight, ["price"] = price, ["stock"] = stock, ["stockWas"] = stockWas.ToString(),
        ["expiry"] = expiry, ["description"] = "Mô tả mới.", ["filterQ"] = "", ["filterStatus"] = "", ["filterCategory"] = "",
    };

    private static async Task<HttpResponseMessage> SaveAsync(Visitor visitor, int id, Dictionary<string, string> form)
    {
        await visitor.PageAsync($"/admin/items?item={id}");
        return await visitor.PostAsync($"/admin/items/{id}/save", form);
    }

    private Task<Product> ReloadAsync(int id) => fixture.WithDbAsync(db => db.Products.AsNoTracking().SingleAsync(p => p.Id == id));

    // ---- the list ----

    [Fact]
    public async Task The_csv_actions_are_buttons_for_a_manager_and_absent_for_staff_and_the_list_swaps_without_a_reload()
    {
        var manager = await (await SignedInAsync(AdminRoles.Manager)).PageAsync("/admin/items");
        Assert.Contains("<a class=\"btn btn--outline admin-orders__action\" href=\"/admin/items/export.csv\">Xuất CSV</a>", manager);
        Assert.Contains("<a class=\"btn btn--outline admin-orders__action\" href=\"/admin/items/import\">Nhập từ CSV</a>", manager);
        Assert.Contains("Bấm vào một món để xem và sửa.", manager);
        Assert.Contains("<noscript><button type=\"submit\" class=\"btn btn--outline admin-filters__apply\">Lọc</button></noscript>", manager);
        foreach (var part in new[] { "count", "body" })
        {
            Assert.Contains($"data-live=\"{part}\"", manager);
        }

        var staff = await (await SignedInAsync(AdminRoles.Staff)).PageAsync("/admin/items");
        Assert.DoesNotContain("Xuất CSV", staff);
        Assert.DoesNotContain("Nhập từ CSV", staff);
    }

    [Fact]
    public async Task The_list_shows_an_item_with_its_price_and_stock_and_opens_it_in_the_form()
    {
        var (id, name) = await ItemAsync(stock: 7, price: 123_000);
        var page = await (await SignedInAsync(AdminRoles.Staff)).PageAsync($"/admin/items?q={name}&item={id}");

        Assert.Contains(name, page);
        Assert.Contains("123.000đ", page);
        Assert.Contains("7 cái", page);
        Assert.Contains("name=\"stockWas\" value=\"7\"", page);
    }

    [Fact]
    public async Task The_status_filter_finds_sold_out_low_and_past_date_items()
    {
        var today = TestDates.TodayInVietnam;
        var (_, soldOut) = await ItemAsync(stock: 0);
        var (_, low) = await ItemAsync(stock: AdminItems.LowStock);
        var (_, plenty) = await ItemAsync(stock: AdminItems.LowStock + 1);
        var (_, expired) = await ItemAsync(stock: 50, expiry: today.AddDays(-1));
        var visitor = await SignedInAsync(AdminRoles.Manager);

        var outPage = await visitor.PageAsync("/admin/items?status=out");
        Assert.Contains(soldOut, outPage);
        Assert.DoesNotContain(low, outPage);

        var lowPage = await visitor.PageAsync("/admin/items?status=low");
        Assert.Contains(low, lowPage);
        Assert.DoesNotContain(soldOut, lowPage);
        Assert.DoesNotContain(plenty, lowPage);

        var expiredPage = await visitor.PageAsync("/admin/items?status=expired");
        Assert.Contains(expired, expiredPage);
        Assert.DoesNotContain(plenty, expiredPage);
    }

    [Fact]
    public async Task The_search_matches_the_name_and_treats_percent_and_underscore_as_plain_characters()
    {
        var (_, name) = await ItemAsync();
        var visitor = await SignedInAsync(AdminRoles.Staff);

        Assert.Contains(name, await visitor.PageAsync($"/admin/items?q={name.ToLowerInvariant()}"));
        Assert.DoesNotContain(name, await visitor.PageAsync("/admin/items?q=%25"));
        Assert.DoesNotContain(name, await visitor.PageAsync("/admin/items?q=_"));
    }

    // ---- saving ----

    [Fact]
    public async Task What_a_save_answers_is_a_toast_and_not_a_banner_that_moves_the_page()
    {
        var (id, _) = await ItemAsync(stock: 10);
        var visitor = await SignedInAsync(AdminRoles.Manager);
        var response = await SaveAsync(visitor, id, Form(10, "4"));

        var raw = WebUtility.HtmlDecode(await (await visitor.GetAsync(response.Headers.Location!.OriginalString)).Content.ReadAsStringAsync(TestContext.Current.CancellationToken));   // Razor writes Vietnamese as entities

        Assert.Contains("<div hidden data-toast=\"success\">Đã lưu món hàng.</div>", raw);   // the script turns it into the toast
        Assert.Contains("<noscript><p class=\"alert alert--success admin-note\" role=\"status\">Đã lưu món hàng.</p></noscript>", raw);   // no script: a banner
        Assert.Matches("<script type=\"module\" src=\"/js/admin-toast[^\"]*\\.js\"", raw);
        Assert.Contains("id=\"toast\"", raw);
        // outside <noscript> the words are in no visible element
        Assert.DoesNotContain("Đã lưu món hàng.", System.Text.RegularExpressions.Regex.Replace(raw, @"<noscript>[\s\S]*?</noscript>|<div hidden data-toast[\s\S]*?</div>", ""));
        // and a page with nothing to say has neither the toast nor its script
        var quiet = await (await visitor.GetAsync("/admin/items")).Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.DoesNotContain("admin-toast", quiet);
        Assert.DoesNotContain("data-toast", quiet);
    }

    [Fact]
    public async Task A_manager_changes_the_texts_the_price_the_weight_the_expiry_and_the_stock_in_one_save()
    {
        var (id, _) = await ItemAsync(stock: 10);
        var visitor = await SignedInAsync(AdminRoles.Manager);

        var response = await SaveAsync(visitor, id, Form(10, "4", price: "120.000", expiry: "2031-05-06"));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal($"/admin/items?item={id}", response.Headers.Location?.OriginalString);
        var product = await ReloadAsync(id);
        Assert.Equal(("Tên mới", "Hãng mới", "Nhật Bản", 250, 120_000L, 4), (product.Name, product.Brand, product.Origin, product.WeightGrams, product.PriceVnd, product.Stock));
        Assert.Equal(new DateOnly(2031, 5, 6), product.ExpiryDate);
        Assert.Equal("Mô tả mới.", product.Description);
        Assert.Contains("Đã lưu món hàng.", await visitor.PageAsync(response.Headers.Location!.OriginalString));
    }

    [Fact]
    public async Task Staff_change_the_stock_and_nothing_else_even_when_they_post_the_other_boxes()
    {
        var (id, name) = await ItemAsync(stock: 10, price: 100_000);
        var visitor = await SignedInAsync(AdminRoles.Staff);

        var response = await SaveAsync(visitor, id, Form(10, "3", price: "1"));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var product = await ReloadAsync(id);
        Assert.Equal((3, 100_000L, name), (product.Stock, product.PriceVnd, product.Name));
    }

    [Fact]
    public async Task A_stale_form_changes_nothing_and_says_so_when_an_order_took_stock_meanwhile()
    {
        var (id, name) = await ItemAsync(stock: 10);
        var visitor = await SignedInAsync(AdminRoles.Manager);
        await visitor.PageAsync($"/admin/items?item={id}");
        await fixture.WithDbAsync(db => db.Products.Where(p => p.Id == id).ExecuteUpdateAsync(s => s.SetProperty(p => p.Stock, 8)));   // an order of 2

        var response = await visitor.PostAsync($"/admin/items/{id}/save", Form(10, "20"));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var product = await ReloadAsync(id);
        Assert.Equal((8, name), (product.Stock, product.Name));
        Assert.Contains("Tồn kho vừa thay đổi", await visitor.PageAsync(response.Headers.Location!.OriginalString));
    }

    [Fact]
    public async Task Saving_only_the_price_does_not_touch_the_stock_even_when_it_moved_meanwhile()
    {
        var (id, _) = await ItemAsync(stock: 10);
        var visitor = await SignedInAsync(AdminRoles.Manager);
        await visitor.PageAsync($"/admin/items?item={id}");
        await fixture.WithDbAsync(db => db.Products.Where(p => p.Id == id).ExecuteUpdateAsync(s => s.SetProperty(p => p.Stock, 8)));

        await visitor.PostAsync($"/admin/items/{id}/save", Form(10, "10", price: "130000"));   // the stock box still shows the old 10

        var product = await ReloadAsync(id);
        Assert.Equal((8, 130_000L), (product.Stock, product.PriceVnd));
    }

    [Theory]
    [InlineData("stock", "abc")]
    [InlineData("stock", "-1")]
    [InlineData("stock", "100001")]
    [InlineData("price", "0")]
    [InlineData("price", "100000001")]
    [InlineData("price", "12x")]
    [InlineData("price", "55.0")]      // not a thousands mark: it must not become 550
    [InlineData("stock", "1.5")]       // nor 15
    [InlineData("weight", "0")]
    [InlineData("name", "   ")]
    [InlineData("expiry", "2031-02-30")]
    public async Task A_bad_box_gives_a_page_with_the_problem_keeps_what_was_typed_and_saves_nothing(string box, string value)
    {
        var (id, name) = await ItemAsync(stock: 10);
        var visitor = await SignedInAsync(AdminRoles.Manager);
        var form = Form(10, "5", name: "Tên gõ dở");
        form[box] = value;

        var response = await SaveAsync(visitor, id, form);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await visitor.TextAsync(response);
        Assert.Contains("Chưa lưu được:", page);
        if (box != "name")
        {
            Assert.Contains("Tên gõ dở", page);
        }

        var product = await ReloadAsync(id);
        Assert.Equal((10, name), (product.Stock, product.Name));
    }

    [Fact]
    public async Task A_missing_item_is_a_notice_never_an_error()
    {
        var visitor = await SignedInAsync(AdminRoles.Manager);

        var response = await SaveAsync(visitor, 999_999_999, Form(10, "5"));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("Không tìm thấy món hàng", await visitor.PageAsync(response.Headers.Location!.OriginalString));
    }

    [Fact]
    public async Task Without_a_stock_was_the_stock_is_never_written()
    {
        var (id, _) = await ItemAsync(stock: 10);
        var visitor = await SignedInAsync(AdminRoles.Manager);
        var form = Form(10, "99");
        form.Remove("stockWas");

        var response = await SaveAsync(visitor, id, form);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(10, (await ReloadAsync(id)).Stock);
    }

    // ---- races ----

    [Fact]
    public async Task Twelve_simultaneous_saves_from_the_same_page_let_exactly_one_change_the_stock()
    {
        var (id, _) = await ItemAsync(stock: 10);

        var results = await Task.WhenAll(Enumerable.Range(11, 12).Select(async n =>
        {
            using var scope = fixture.Factory.Services.CreateScope();
            var items = scope.ServiceProvider.GetRequiredService<AdminItems>();
            var form = new AdminItemForm("Tên", "Hãng", "VN", "100", "50000", n.ToString(), "10", "", "Mô tả");
            return (n, (await items.SaveAsync(id, form, canEditAll: true)).Outcome);
        }));

        var winners = results.Where(r => r.Outcome == ItemSave.Saved).ToList();
        Assert.Single(winners);
        Assert.Equal(11, results.Count(r => r.Outcome == ItemSave.Stale));
        Assert.Equal(winners[0].n, (await ReloadAsync(id)).Stock);
    }
}
