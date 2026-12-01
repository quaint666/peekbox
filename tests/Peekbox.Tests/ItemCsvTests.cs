using System.Net;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Peekbox.Web.Data;
using Peekbox.Web.Security.Admin;
using Peekbox.Web.Services;

namespace Peekbox.Tests;

// Items from and to a CSV (wave 4a). The parser on its own, the export (with its formula guard), and the import in two steps: the file is read
// and shown first and nothing is written; the confirmation writes all of it or none of it, and refuses when a stock changed meanwhile.
[Collection(DatabaseCollection.Name)]
public class ItemCsvTests(PeekboxFixture fixture) : IAsyncLifetime
{
    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    // The items a test made for itself go with the test: the catalogue tests count every item in the shared database.
    public async ValueTask DisposeAsync() => await AdminTestKit.DeleteTestProductsAsync(fixture);

    // ---- the parser ----

    [Fact]
    public void The_parser_reads_quotes_doubled_quotes_commas_and_line_breaks_inside_quotes()
    {
        var (records, problem) = ItemCsv.Parse("a,\"b,c\",\"d \"\"e\"\"\"\r\n\"line\nbreak\",x,y\n");

        Assert.Null(problem);
        Assert.Equal(["a", "b,c", "d \"e\""], records[0]);
        Assert.Equal(["line\nbreak", "x", "y"], records[1]);
    }

    [Theory]
    [InlineData("a,b\r\nc,d", 2)]          // no line break at the end
    [InlineData("a,b\nc,d\n", 2)]
    [InlineData("a,b\rc,d\r", 2)]
    [InlineData("a,b\n\n\nc,d\n", 2)]      // blank lines are skipped
    [InlineData("﻿a,b\nc,d\n", 2)]    // a byte order mark is ignored
    [InlineData("", 0)]
    public void The_parser_counts_records_whatever_the_line_ends(string text, int expected)
    {
        var (records, problem) = ItemCsv.Parse(text);

        Assert.Null(problem);
        Assert.Equal(expected, records.Count);
        if (expected > 0)
        {
            Assert.Equal("a", records[0][0]);
        }
    }

    [Theory]
    [InlineData("a,\"unterminated\n")]
    [InlineData("a,b\"c\n")]
    [InlineData("a,\"b\"c\n")]
    [InlineData("a,b\0c\n")]
    public void The_parser_refuses_a_broken_file_with_a_message_not_an_exception(string text)
    {
        var (_, problem) = ItemCsv.Parse(text);

        Assert.NotNull(problem);
    }

    [Fact]
    public void The_parser_refuses_too_many_rows_a_field_too_long_and_too_many_columns()
    {
        Assert.NotNull(ItemCsv.Parse(string.Join("\n", Enumerable.Range(0, ItemCsv.MaxRows + 5).Select(n => "a,b"))).Problem);
        Assert.NotNull(ItemCsv.Parse("a," + new string('x', ItemCsv.MaxFieldLength + 1) + "\n").Problem);
        Assert.NotNull(ItemCsv.Parse(string.Join(",", Enumerable.Range(0, ItemCsv.MaxFields + 3).Select(n => "c"))).Problem);
    }

    [Theory]
    [InlineData("=1+1", "'=1+1")]
    [InlineData("+84", "'+84")]
    [InlineData("-5", "'-5")]
    [InlineData("@SUM(A1)", "'@SUM(A1)")]
    [InlineData("\tx", "'\tx")]
    [InlineData("Trà sen", "Trà sen")]
    [InlineData("a,b", "\"a,b\"")]
    [InlineData("say \"hi\"", "\"say \"\"hi\"\"\"")]
    public void A_text_cell_is_guarded_against_formulas_and_quoted_when_needed(string value, string expected)
    {
        Assert.Equal(expected, ItemCsv.Cell(value));
    }

    [Fact]
    public void A_number_cell_is_not_guarded_so_a_negative_sign_would_stay_a_number()
    {
        Assert.Equal("-5", ItemCsv.Cell("-5", text: false));
    }

    // ---- the screens ----

    private async Task<Visitor> SignedInAsync(string role = AdminRoles.Manager) =>
        await AdminTestKit.SignedInAsync(fixture, await AdminTestKit.CreateUserAsync(fixture, role));

    private async Task<(int Id, string Slug, string Name)> ItemAsync(int stock = 10, long price = 100_000, DateOnly? expiry = null, string? name = null)
    {
        var slug = "zz-test-" + Guid.NewGuid().ToString("N")[..12];
        name ??= "Món CSV " + Guid.NewGuid().ToString("N")[..8];
        var id = await fixture.WithDbAsync(async db =>
        {
            var category = await db.Categories.AsNoTracking().OrderBy(c => c.SortOrder).FirstAsync();
            var product = new Product
            {
                Slug = slug, CategoryId = category.Id, Name = name, Brand = "Hãng thử", Origin = "Việt Nam", WeightGrams = 200, ExpiryDate = expiry,
                PriceVnd = price, Stock = stock, Description = "Mô tả thử.", ImagePath = "/images/x.webp",
            };
            db.Products.Add(product);
            await db.SaveChangesAsync();
            return product.Id;
        });
        return (id, slug, name);
    }

    private Task<Product> ReloadAsync(string slug) => fixture.WithDbAsync(db => db.Products.AsNoTracking().SingleAsync(p => p.Slug == slug));

    private static async Task<HttpResponseMessage> UploadAsync(Visitor visitor, byte[] bytes, string path = "/admin/items/import")
    {
        await visitor.PageAsync("/admin/items/import");
        using var content = new MultipartFormDataContent { { new StringContent(visitor.FormToken), "__RequestVerificationToken" } };
        content.Add(new ByteArrayContent(bytes), "file", "items.csv");
        return await visitor.SendRawAsync(new HttpRequestMessage(HttpMethod.Post, path) { Content = content });
    }

    private static Task<HttpResponseMessage> UploadAsync(Visitor visitor, string text) => UploadAsync(visitor, new UTF8Encoding(false).GetBytes(text));

    private static string Payload(string page)
    {
        var match = System.Text.RegularExpressions.Regex.Match(page, "name=\"payload\" value=\"([^\"]+)\"");
        Assert.True(match.Success, "no confirmation box in the page");
        return match.Groups[1].Value;
    }

    private static string Csv(params string[] lines) => string.Join("\r\n", lines) + "\r\n";

    [Fact]
    public async Task Staff_cannot_export_open_the_import_or_post_to_it()
    {
        var staff = await SignedInAsync(AdminRoles.Staff);

        Assert.StartsWith("/admin/denied", AdminTestKit.Where(await staff.GetAsync("/admin/items/export.csv")));
        Assert.StartsWith("/admin/denied", AdminTestKit.Where(await staff.GetAsync("/admin/items/import")));
        await staff.PageAsync("/admin/account");
        Assert.StartsWith("/admin/denied", AdminTestKit.Where(await staff.PostAsync("/admin/items/import/apply", new() { ["payload"] = "x" })));
    }

    [Fact]
    public async Task The_export_has_the_header_a_byte_order_mark_every_item_and_no_formula_can_start_a_cell()
    {
        var (_, slug, _) = await ItemAsync(stock: 7, price: 55_000, expiry: new DateOnly(2027, 5, 30), name: "=HYPERLINK(\"x\")");
        var visitor = await SignedInAsync();

        var response = await visitor.GetAsync("/admin/items/export.csv");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/csv; charset=utf-8", response.Content.Headers.ContentType?.ToString());
        Assert.Matches(@"attachment; filename=mon-hang-\d{4}-\d{2}-\d{2}\.csv", response.Content.Headers.ContentDisposition?.ToString());
        var bytes = await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken);
        Assert.Equal([0xEF, 0xBB, 0xBF], bytes[..3]);
        var text = Encoding.UTF8.GetString(bytes);
        Assert.StartsWith("﻿slug,name,price,stock,expiry\r\n", text);
        Assert.Contains($"{slug},\"'=HYPERLINK(\"\"x\"\")\",55000,7,2027-05-30\r\n", text);
    }

    [Fact]
    public async Task A_file_exported_and_sent_back_unchanged_has_nothing_to_change()
    {
        await ItemAsync();
        var visitor = await SignedInAsync();
        var exported = await (await visitor.GetAsync("/admin/items/export.csv")).Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken);

        var page = await visitor.TextAsync(await UploadAsync(visitor, exported));

        Assert.Contains("Không có gì thay đổi", page);
        Assert.DoesNotContain("name=\"payload\"", page);
    }

    [Fact]
    public async Task The_preview_shows_every_change_and_writes_nothing_and_the_confirmation_writes_it_all_and_logs_it()
    {
        var a = await ItemAsync(stock: 10, price: 100_000, expiry: new DateOnly(2027, 5, 30));
        var b = await ItemAsync(stock: 4, price: 50_000, expiry: new DateOnly(2027, 6, 30));
        var c = await ItemAsync(stock: 9, price: 70_000);
        var name = await AdminTestKit.CreateUserAsync(fixture, AdminRoles.Manager);
        var visitor = await AdminTestKit.SignedInAsync(fixture, name);

        var response = await UploadAsync(visitor, Csv(
            "Slug,Name,Price,Stock,Expiry",
            $"{a.Slug},ignored name,120.000,8,2027-12-01",   // price with a dot as a thousands mark, a new date
            $"{b.Slug},,,0,-",                                // blank price: unchanged; "-" clears the date
            $"{c.Slug},,70000,9,"));                          // the same values: nothing to change
        var page = await visitor.TextAsync(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Xem trước: 2 món sẽ đổi", page);
        Assert.Contains("100.000đ → 120.000đ", page);
        Assert.Contains("10 → 8", page);
        Assert.Contains("4 → 0", page);
        Assert.Contains("giữ nguyên", page);
        Assert.Equal((10, 100_000L), ((await ReloadAsync(a.Slug)).Stock, (await ReloadAsync(a.Slug)).PriceVnd));   // nothing written yet

        var confirmed = await visitor.PostAsync("/admin/items/import/apply", new() { ["payload"] = Payload(page) });

        Assert.Equal(HttpStatusCode.Redirect, confirmed.StatusCode);
        var ra = await ReloadAsync(a.Slug);
        Assert.Equal((8, 120_000L, new DateOnly(2027, 12, 1), "Món CSV".Length > 0 ? a.Name : ""), (ra.Stock, ra.PriceVnd, ra.ExpiryDate!.Value, ra.Name));   // the name column is never imported
        var rb = await ReloadAsync(b.Slug);
        Assert.Equal((0, 50_000L, (DateOnly?)null), (rb.Stock, rb.PriceVnd, rb.ExpiryDate));
        Assert.Equal((9, 70_000L), ((await ReloadAsync(c.Slug)).Stock, (await ReloadAsync(c.Slug)).PriceVnd));
        Assert.Contains("Đã nhập CSV: cập nhật 2 món.", await visitor.PageAsync(confirmed.Headers.Location!.OriginalString));
        var line = await fixture.WithDbAsync(db => db.AdminAudit.AsNoTracking().SingleAsync(e => e.UserName == name));
        Assert.Equal((AuditActions.CsvImport, "2 món được cập nhật"), (line.Action, line.Summary));
    }

    [Fact]
    public async Task One_bad_line_stops_the_whole_file_and_nothing_is_written_even_for_the_good_lines()
    {
        var a = await ItemAsync(stock: 10);
        var visitor = await SignedInAsync();

        var page = await visitor.TextAsync(await UploadAsync(visitor, Csv("slug,stock", $"{a.Slug},3", "no-such-slug,1")));

        Assert.Contains("Tệp chưa dùng được, chưa có gì được ghi", page);
        Assert.Contains("Dòng 3", page);
        Assert.DoesNotContain("name=\"payload\"", page);
        Assert.Equal(10, (await ReloadAsync(a.Slug)).Stock);
    }

    [Theory]
    [InlineData("price", "=1+1")]
    [InlineData("price", "0")]
    [InlineData("price", "-5")]
    [InlineData("price", "abc")]
    [InlineData("price", "100000001")]
    [InlineData("stock", "-1")]
    [InlineData("stock", "1.5")]
    [InlineData("stock", "100001")]
    [InlineData("stock", "ten")]
    [InlineData("expiry", "2027-02-30")]
    [InlineData("expiry", "30/05/2027")]
    [InlineData("expiry", "soon")]
    public async Task A_bad_value_is_a_line_with_its_number_and_the_slug_and_writes_nothing(string column, string value)
    {
        var a = await ItemAsync(stock: 10, price: 100_000);
        var visitor = await SignedInAsync();

        var page = await visitor.TextAsync(await UploadAsync(visitor, Csv($"slug,{column}", $"{a.Slug},{value}")));

        Assert.Contains($"Dòng 2 (\"{a.Slug}\")", page);
        Assert.Equal((10, 100_000L), ((await ReloadAsync(a.Slug)).Stock, (await ReloadAsync(a.Slug)).PriceVnd));
    }

    [Theory]
    [InlineData("")]
    [InlineData("name,price\r\nx,1\r\n")]            // no slug column
    [InlineData("slug,name\r\nx,y\r\n")]              // nothing to change
    [InlineData("slug,slug,stock\r\nx,x,1\r\n")]      // a column twice
    [InlineData("slug,stock\r\n\"open,1\r\n")]        // a broken quote
    public async Task A_file_with_a_wrong_header_or_a_broken_shape_is_refused_with_a_message(string text)
    {
        var visitor = await SignedInAsync();

        var response = await UploadAsync(visitor, text);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await visitor.TextAsync(response);
        Assert.True(page.Contains("chưa có gì được ghi") || page.Contains("Chọn một tệp CSV."), "a message is shown");
        Assert.DoesNotContain("name=\"payload\"", page);
    }

    [Fact]
    public async Task Duplicate_slugs_a_blank_slug_and_a_slug_with_markup_are_each_a_line_and_the_markup_is_shown_as_text()
    {
        var a = await ItemAsync();
        var visitor = await SignedInAsync();

        var response = await UploadAsync(visitor, Csv("slug,stock", $"{a.Slug},1", $"{a.Slug},2", ",3", "<script>alert(1)</script>,4"));
        var raw = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var text = System.Net.WebUtility.HtmlDecode(raw);

        Assert.Contains("bị lặp trong tệp", text);   // the page's Vietnamese is entity-encoded in the raw answer, so read it decoded
        Assert.Contains("thiếu slug", text);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", raw);
        Assert.DoesNotContain("<script>alert(1)</script>", raw);
    }

    [Fact]
    public async Task A_file_that_is_not_utf8_is_too_big_or_has_too_many_rows_is_refused()
    {
        var visitor = await SignedInAsync();

        var notUtf8 = await visitor.TextAsync(await UploadAsync(visitor, [0x73, 0x6C, 0x75, 0x67, 0x0A, 0xFF, 0xFE, 0x0A]));
        Assert.Contains("không phải UTF-8", notUtf8);

        var tooBig = await visitor.TextAsync(await UploadAsync(visitor, new string('a', ItemCsv.MaxBytes + 10)));
        Assert.Contains("Tệp lớn quá", tooBig);

        var manyRows = await visitor.TextAsync(await UploadAsync(visitor, Csv(["slug,stock", .. Enumerable.Range(0, ItemCsv.MaxRows + 5).Select(n => $"s{n},1")])));
        Assert.Contains("quá 500 dòng", manyRows);
    }

    [Fact]
    public async Task When_the_stock_changed_between_the_preview_and_the_confirmation_nothing_is_written()
    {
        var a = await ItemAsync(stock: 10, price: 100_000);
        var b = await ItemAsync(stock: 10, price: 100_000);
        var visitor = await SignedInAsync();
        var page = await visitor.TextAsync(await UploadAsync(visitor, Csv("slug,price,stock", $"{a.Slug},120000,5", $"{b.Slug},130000,5")));
        await fixture.WithDbAsync(db => db.Products.Where(p => p.Slug == b.Slug).ExecuteUpdateAsync(s => s.SetProperty(p => p.Stock, 7)));   // an order took 3

        var confirmed = await visitor.PostAsync("/admin/items/import/apply", new() { ["payload"] = Payload(page) });

        Assert.Equal(HttpStatusCode.Redirect, confirmed.StatusCode);
        Assert.Contains("vừa thay đổi", await visitor.PageAsync(confirmed.Headers.Location!.OriginalString));
        var ra = await ReloadAsync(a.Slug);
        Assert.Equal((10, 100_000L), (ra.Stock, ra.PriceVnd));    // the good row was rolled back with the rest
        Assert.Equal((7, 100_000L), ((await ReloadAsync(b.Slug)).Stock, (await ReloadAsync(b.Slug)).PriceVnd));
    }

    [Fact]
    public async Task A_changed_box_another_persons_box_and_no_box_are_refused_and_write_nothing()
    {
        var a = await ItemAsync(stock: 10);
        var visitor = await SignedInAsync();
        var page = await visitor.TextAsync(await UploadAsync(visitor, Csv("slug,stock", $"{a.Slug},1")));
        var payload = Payload(page);
        var other = await SignedInAsync();
        await other.PageAsync("/admin/items/import");

        foreach (var (who, box) in new[] { (visitor, payload[..^4] + "AAAA"), (other, payload), (visitor, ""), (visitor, "not-a-box") })
        {
            await who.PageAsync("/admin/items/import");
            var response = await who.PostAsync("/admin/items/import/apply", new() { ["payload"] = box });

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains("đã hết hạn hoặc không dùng được", await who.TextAsync(response));
        }

        Assert.Equal(10, (await ReloadAsync(a.Slug)).Stock);
    }

    [Fact]
    public async Task The_same_confirmation_sent_six_times_at_once_applies_once_and_the_others_are_stale()
    {
        var a = await ItemAsync(stock: 10);
        var visitor = await SignedInAsync();
        var userId = await fixture.WithDbAsync(db => db.Users.OrderByDescending(u => u.Id).Select(u => u.Id).FirstAsync());
        string payload;
        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var preview = await scope.ServiceProvider.GetRequiredService<AdminItemsCsv>().PreviewAsync(Csv("slug,stock", $"{a.Slug},3"), userId, TestContext.Current.CancellationToken);
            payload = preview.Payload!;
        }

        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(async _ =>
        {
            using var scope = fixture.Factory.Services.CreateScope();
            return (await scope.ServiceProvider.GetRequiredService<AdminItemsCsv>().ApplyAsync(payload, userId)).Outcome;
        }));

        Assert.Equal(1, results.Count(r => r == ItemCsvApply.Applied));
        Assert.Equal(5, results.Count(r => r == ItemCsvApply.Stale));
        Assert.Equal(3, (await ReloadAsync(a.Slug)).Stock);
        _ = visitor;
    }
}
