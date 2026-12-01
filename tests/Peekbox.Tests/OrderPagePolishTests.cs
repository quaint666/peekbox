using Microsoft.EntityFrameworkCore;
using Peekbox.Web.Data;

using static Peekbox.Tests.AdminOrdersKit;

namespace Peekbox.Tests;

// The customer's order page, polished (wave 3): the tracking code the shop typed in the admin, the button that copies the page's
// address, and a style sheet for paper.
[Collection(DatabaseCollection.Name)]
public class OrderPagePolishTests(PeekboxFixture fixture)
{
    private async Task<string> PageOfAsync(int id)
    {
        var token = (await ReloadAsync(fixture, id)).Token;
        return await new Visitor(fixture.Client()).PageAsync($"/orders/{token}");
    }

    [Fact]
    public async Task The_tracking_code_shows_in_the_delivery_facts_once_the_shop_has_typed_one()
    {
        var withCode = await OrderAsync(fixture, AdminOrdersKit.Day(), trackingCode: "VN123456789");
        var without = await OrderAsync(fixture, AdminOrdersKit.Day());

        var page = await PageOfAsync(withCode);

        Assert.Contains("Mã vận đơn:</dt> <dd>VN123456789</dd>", page);
        Assert.DoesNotContain("Mã vận đơn", await PageOfAsync(without));
    }

    [Fact]
    public async Task A_tracking_code_with_markup_is_shown_as_text()
    {
        var id = await OrderAsync(fixture, AdminOrdersKit.Day(), trackingCode: "<b>x</b>");
        var token = (await ReloadAsync(fixture, id)).Token;

        // The raw answer: the Visitor's text is already decoded, which would hide a missing encoding.
        var raw = await (await fixture.Client().GetAsync($"/orders/{token}", TestContext.Current.CancellationToken)).Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Contains("&lt;b&gt;x&lt;/b&gt;", raw);
        Assert.DoesNotContain("<b>x</b>", raw);
    }

    [Fact]
    public async Task The_copy_button_carries_the_address_of_this_orders_page_and_loads_the_share_script()
    {
        var id = await OrderAsync(fixture, AdminOrdersKit.Day());
        var token = (await ReloadAsync(fixture, id)).Token;

        var page = await PageOfAsync(id);

        Assert.Contains($"data-share-url=\"https://localhost/orders/{token}\"", page);
        Assert.Contains("data-share-copy hidden", page);
        Assert.Matches(@"<script type=""module"" src=""/js/share\.(?:[a-z0-9]+\.)?js(?:\?v=[^""]*)?"">", page);
    }

    [Fact]
    public async Task The_style_sheet_has_a_print_part_that_leaves_out_the_shops_frame_and_the_buttons()
    {
        var css = await new Visitor(fixture.Client()).PageAsync("/css/orders.css");

        var print = css[css.IndexOf("@media print", StringComparison.Ordinal)..];
        foreach (var hidden in new[] { ".site-header", ".site-footer", ".float-stack", ".order-actions", ".order-share" })
        {
            Assert.Contains(hidden, print);
        }
    }
}
