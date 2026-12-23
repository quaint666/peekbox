using System.Globalization;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Peekbox.Web.Data;
using Peekbox.Web.Models;
using Peekbox.Web.Security.Admin;
using Peekbox.Web.Services;

using static Peekbox.Tests.TestDates;

namespace Peekbox.Tests;

// The company invoice (F45, wave 4b): a checkbox on the checkout; ticked, a company name, a tax code (10 digits, or 13 with a branch suffix) and an
// address are required and stored with the order; unticked, whatever is in the boxes is ignored. The site records the request; it issues nothing.
[Collection(DatabaseCollection.Name)]
public class InvoiceTests(PeekboxFixture fixture)
{
    // ---- the tax code ----

    [Theory]
    [InlineData("0123456789", "0123456789")]
    [InlineData(" 0123456789 ", "0123456789")]
    [InlineData("0123 456 789", "0123456789")]
    [InlineData("0123.456.789", "0123456789")]
    [InlineData("0123456789-001", "0123456789-001")]
    [InlineData("0123456789001", "0123456789-001")]
    [InlineData("0123 456 789 - 001", "0123456789-001")]
    public void A_tax_code_of_ten_digits_or_ten_with_a_three_digit_branch_is_normalised(string typed, string expected)
    {
        Assert.Equal(expected, CheckoutCheck.NormalizeTaxCode(typed));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("012345678")]          // nine
    [InlineData("01234567890")]        // eleven
    [InlineData("0123456789-00")]
    [InlineData("0123456789-0011")]
    [InlineData("0123456789--001")]
    [InlineData("abcdefghij")]
    [InlineData("0123456789a")]
    [InlineData("０１２３４５６７８９")]   // full-width digits are not digits here
    [InlineData("0123456789\n001")]
    public void Anything_else_is_not_a_tax_code(string typed)
    {
        Assert.Null(CheckoutCheck.NormalizeTaxCode(typed));
    }

    // ---- the checks ----

    private static CheckoutForm GoodForm(bool invoice, string company = "Công ty TNHH Ví Dụ", string tax = "0123456789", string address = "1 Lê Lợi, Quận 1") => new()
    {
        SenderName = "Nguyễn Văn A", SenderPhone = "0900000000", SenderEmail = "ten@example.com", RecipientName = "Trần Thị B", RecipientPhone = "0900111111",
        Ward = 1, Street = "12 đường mẫu", InvoiceRequested = invoice, InvoiceCompany = company, InvoiceTaxCode = tax, InvoiceAddress = address,
    };

    [Fact]
    public void A_ticked_box_with_good_values_gives_the_invoice_in_the_request()
    {
        var errors = CheckoutCheck.Check(GoodForm(true, tax: "0123 456 789-001"), new HashSet<int> { 1 }, out var request);

        Assert.Empty(errors);
        Assert.Equal(new InvoiceRequest("Công ty TNHH Ví Dụ", "0123456789-001", "1 Lê Lợi, Quận 1"), request!.Invoice);
    }

    [Fact]
    public void An_unticked_box_ignores_what_is_in_the_other_three_even_when_it_is_wrong()
    {
        var errors = CheckoutCheck.Check(GoodForm(false, company: "", tax: "garbage", address: new string('x', 5000)), new HashSet<int> { 1 }, out var request);

        Assert.Empty(errors);
        Assert.Null(request!.Invoice);
    }

    [Fact]
    public void A_ticked_box_with_nothing_in_it_has_one_error_for_each_box_and_links_to_it()
    {
        var errors = CheckoutCheck.Check(GoodForm(true, company: " ", tax: "", address: ""), new HashSet<int> { 1 }, out var request);

        Assert.Null(request);
        Assert.Equal(["invoice-company", "invoice-tax-code", "invoice-address"], errors.Select(e => e.Field));
    }

    [Fact]
    public void A_company_or_an_address_over_the_limit_is_refused()
    {
        var errors = CheckoutCheck.Check(GoodForm(true, company: new string('c', InvoiceRules.CompanyMax + 1), address: new string('a', InvoiceRules.AddressMax + 1)), new HashSet<int> { 1 }, out _);

        Assert.Equal(["invoice-company", "invoice-address"], errors.Select(e => e.Field));
    }

    // ---- through HTTP ----

    private async Task<string> HamperAsync(DateOnly day)
    {
        var token = Guid.NewGuid().ToString("N");
        await fixture.WithDbAsync(async db =>
        {
            var hamper = new Hamper { Token = token, BudgetVnd = 500_000, DeliveryDate = day, PackagingId = "hard-bow", CreatedAt = TestClock.Instance.GetUtcNow(), UpdatedAt = TestClock.Instance.GetUtcNow() };
            hamper.Items.Add(new HamperItem { ProductId = (await db.Products.SingleAsync(p => p.Slug == "tra-sen")).Id, Quantity = 1 });
            db.Hampers.Add(hamper);
            return await db.SaveChangesAsync();
        });
        return token;
    }

    private async Task<Dictionary<string, string>> FormAsync(bool invoice, string company = "Công ty TNHH Ví Dụ", string tax = "0123456789001", string address = "1 Lê Lợi, Quận 1")
    {
        var ward = await fixture.WithDbAsync(db => db.Wards.AsNoTracking().OrderBy(w => w.SortOrder).FirstAsync(w => w.Ring == 1));
        var form = new Dictionary<string, string>
        {
            ["senderName"] = "Nguyễn Văn A", ["senderPhone"] = "0900 000 000", ["senderEmail"] = "ten@example.com", ["recipientName"] = "Trần Thị B",
            ["recipientPhone"] = "0900.111.111", ["ward"] = ward.Id.ToString(CultureInfo.InvariantCulture), ["street"] = "12 đường mẫu", ["window"] = "Afternoon",
            ["payment"] = "CashOnDelivery", ["invoiceCompany"] = company, ["invoiceTaxCode"] = tax, ["invoiceAddress"] = address,
        };
        if (invoice)
        {
            form["invoiceRequested"] = "true";
        }

        return form;
    }

    private async Task<(Visitor Visitor, string OrderToken)> PlaceAsync(Dictionary<string, string> form, int dayOffset)
    {
        var visitor = new Visitor(fixture.Client(), await HamperAsync(Delivery.AddDays(dayOffset)));
        await visitor.PageAsync("/checkout");
        var response = await visitor.PostAsync("/checkout", form);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return (visitor, response.Headers.Location!.OriginalString.Split('/').Last());
    }

    private async Task<Dictionary<string, int>> StockAsync() => await fixture.WithDbAsync(db => db.Products.AsNoTracking().ToDictionaryAsync(p => p.Slug, p => p.Stock));

    [Fact]
    public async Task A_ticked_invoice_is_stored_normalised_and_shown_on_the_order_page_and_in_the_admin()
    {
        var stock = await StockAsync();
        try
        {
            var (visitor, token) = await PlaceAsync(await FormAsync(true), 61);

            var order = await fixture.WithDbAsync(db => db.Orders.AsNoTracking().SingleAsync(o => o.Token == token));
            Assert.Equal(("Công ty TNHH Ví Dụ", "0123456789-001", "1 Lê Lợi, Quận 1"), (order.InvoiceCompanyName, order.InvoiceTaxCode, order.InvoiceAddress));
            Assert.True(order.InvoiceRequested);
            Assert.Contains("Hóa đơn công ty</dt> <dd>Công ty TNHH Ví Dụ, MST 0123456789-001, 1 Lê Lợi, Quận 1</dd>", await visitor.PageAsync($"/orders/{token}"));

            var staff = await AdminTestKit.SignedInAsync(fixture, await AdminTestKit.CreateUserAsync(fixture, AdminRoles.Staff));
            Assert.Contains("Xuất hóa đơn công ty:</span> Công ty TNHH Ví Dụ, MST 0123456789-001", await staff.PageAsync($"/admin/orders?date=&order={order.Id}"));
        }
        finally
        {
            await TestOrders.RestoreStockAsync(fixture, stock);
        }
    }

    [Fact]
    public async Task An_unticked_invoice_stores_nothing_even_with_the_boxes_filled_and_the_pages_do_not_mention_it()
    {
        var stock = await StockAsync();
        try
        {
            var (visitor, token) = await PlaceAsync(await FormAsync(false), 62);

            var order = await fixture.WithDbAsync(db => db.Orders.AsNoTracking().SingleAsync(o => o.Token == token));
            Assert.Equal((null, null, null), (order.InvoiceCompanyName, order.InvoiceTaxCode, order.InvoiceAddress));
            Assert.False(order.InvoiceRequested);
            Assert.DoesNotContain("Hóa đơn công ty", await visitor.PageAsync($"/orders/{token}"));
        }
        finally
        {
            await TestOrders.RestoreStockAsync(fixture, stock);
        }
    }

    [Fact]
    public async Task A_refused_invoice_puts_the_form_back_ticked_with_what_was_typed_and_an_error_for_each_wrong_box_and_places_nothing()
    {
        var stock = await StockAsync();
        var visitor = new Visitor(fixture.Client(), await HamperAsync(Delivery.AddDays(63)));
        await visitor.PageAsync("/checkout");

        var response = await visitor.PostAsync("/checkout", await FormAsync(true, company: "Công ty đang gõ dở", tax: "12345", address: ""));
        var html = await visitor.TextAsync(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("<li><a href=\"#invoice-tax-code\">Mã số thuế chưa đúng</a></li>", html);
        Assert.Contains("<li><a href=\"#invoice-address\">Nhập địa chỉ xuất hóa đơn</a></li>", html);
        Assert.DoesNotContain("href=\"#invoice-company\"", html);
        Assert.Contains("value=\"Công ty đang gõ dở\"", html);
        Assert.Contains("value=\"12345\"", html);
        Assert.Contains("id=\"invoice-requested\" name=\"invoiceRequested\" value=\"true\" checked=\"checked\"", html);
        Assert.Equal(stock["tra-sen"], (await StockAsync())["tra-sen"]);
    }

    [Fact]
    public async Task A_company_name_with_markup_is_shown_as_text()
    {
        var stock = await StockAsync();
        try
        {
            var (visitor, token) = await PlaceAsync(await FormAsync(true, company: "<script>alert(1)</script>"), 64);

            var raw = await (await fixture.Client().GetAsync($"/orders/{token}", TestContext.Current.CancellationToken)).Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", raw);
            Assert.DoesNotContain("<script>alert(1)</script>", raw);
            _ = visitor;
        }
        finally
        {
            await TestOrders.RestoreStockAsync(fixture, stock);
        }
    }

    [Fact]
    public async Task The_checkout_page_has_the_box_and_the_three_fields_and_the_fields_are_hidden_by_css_only_until_it_is_ticked()
    {
        var visitor = new Visitor(fixture.Client(), await HamperAsync(Delivery.AddDays(65)));

        var html = await visitor.PageAsync("/checkout");
        var css = await new Visitor(fixture.Client()).PageAsync("/css/checkout.css");

        Assert.Contains("name=\"invoiceRequested\"", html);
        Assert.Contains("name=\"invoiceCompany\"", html);
        Assert.Contains("name=\"invoiceTaxCode\"", html);
        Assert.Contains("name=\"invoiceAddress\"", html);
        Assert.DoesNotContain("checked=\"checked\" ", html.Split("id=\"invoice-requested\"")[1].Split("</label>")[0] + " ");   // unticked at first
        Assert.Contains(":has(#invoice-requested:checked)", css);
    }

    // ---- the database ----

    [Theory]
    [InlineData("Công ty", "12345", "Địa chỉ")]            // a tax code that is not one
    [InlineData("Công ty", "0123456789", null)]            // an address missing
    [InlineData(null, "0123456789", "Địa chỉ")]            // a name missing
    [InlineData("", "0123456789", "Địa chỉ")]              // a name empty
    public async Task The_database_refuses_an_invoice_that_is_half_there_or_has_a_wrong_tax_code(string? company, string? tax, string? address)
    {
        var stock = await StockAsync();
        try
        {
            var (_, token) = await PlaceAsync(await FormAsync(false), 66);

            var refused = await Assert.ThrowsAnyAsync<Exception>(() => fixture.WithDbAsync(db => db.Orders.Where(o => o.Token == token).ExecuteUpdateAsync(s => s
                .SetProperty(o => o.InvoiceCompanyName, company).SetProperty(o => o.InvoiceTaxCode, tax).SetProperty(o => o.InvoiceAddress, address))));

            Assert.Equal("23514", (refused as Npgsql.PostgresException ?? refused.InnerException as Npgsql.PostgresException)?.SqlState);   // check_violation
        }
        finally
        {
            await TestOrders.RestoreStockAsync(fixture, stock);
        }
    }
}
