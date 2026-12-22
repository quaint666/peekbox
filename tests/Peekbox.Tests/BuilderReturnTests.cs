using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

using static Peekbox.Tests.TestDates;

namespace Peekbox.Tests;

// Step 1 sends the visitor back to the item page they came from (decision 2026-12-21): the item page's link to step 1 carries
// from=item&on={slug}, the form keeps both as hidden fields, and the save returns to that item. The address is built on the
// server from an item that exists, so no value of "on" can send anyone elsewhere.
[Collection(DatabaseCollection.Name)]
public class BuilderReturnTests(PeekboxFixture fixture)
{
    private const string ToStep2 = "/builder/chon-mon";

    private Visitor NewVisitor() =>
        new(fixture.Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = false }));

    private static Dictionary<string, string> Good(string? from = null, string? on = null)
    {
        var fields = new Dictionary<string, string> { ["budget"] = "500000", ["deliveryDate"] = Delivery.ToString("yyyy-MM-dd") };
        if (from is not null)
        {
            fields["from"] = from;
        }

        if (on is not null)
        {
            fields["on"] = on;
        }

        return fields;
    }

    private static string Hidden(string name, string value) => $"<input type=\"hidden\" name=\"{name}\" value=\"{value}\"";

    [Fact]
    public async Task A_save_that_came_from_an_item_goes_back_to_that_item_at_the_add_control()
    {
        var response = await NewVisitor().PostAsync("/builder", Good("item", "tra-sen"));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/items/tra-sen#them", response.Headers.Location?.OriginalString);
    }

    [Theory]
    [InlineData("item", "khong-co-mon-nay")]   // an item that does not exist
    [InlineData("item", "")]
    [InlineData("item", "//evil.com")]
    [InlineData("item", "https://evil.com")]
    [InlineData("item", "tra-sen/../../x")]
    [InlineData("item", "%00")]
    [InlineData("review", "tra-sen")]   // a place that is not the item page
    [InlineData("https://evil.com", "tra-sen")]
    public async Task Any_other_place_or_item_goes_on_to_step_2_as_before(string from, string on)
    {
        var response = await NewVisitor().PostAsync("/builder", Good(from, on));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(ToStep2, response.Headers.Location?.OriginalString);
    }

    // A real NUL byte is refused by the app before the save (400), never a 500 from the database and never a redirect.
    [Fact]
    public async Task An_item_name_with_a_NUL_byte_is_refused()
    {
        var response = await NewVisitor().PostAsync("/builder", Good("item", "tra-sen\0"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(response.Headers.Location);
    }

    [Fact]
    public async Task From_the_item_without_an_item_and_a_save_without_from_go_on_to_step_2()
    {
        var visitor = NewVisitor();

        Assert.Equal(ToStep2, (await visitor.PostAsync("/builder", Good("item"))).Headers.Location?.OriginalString);
        Assert.Equal(ToStep2, (await NewVisitor().PostAsync("/builder", Good())).Headers.Location?.OriginalString);
        Assert.Equal(ToStep2, (await NewVisitor().PostAsync("/builder", Good(on: "tra-sen"))).Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task The_form_carries_the_item_it_came_from_as_hidden_fields_and_a_made_up_one_is_not_carried()
    {
        var visitor = NewVisitor();

        var html = await visitor.RawPageAsync("/builder?from=item&on=tra-sen");
        Assert.Contains(Hidden("from", "item"), html);
        Assert.Contains(Hidden("on", "tra-sen"), html);

        foreach (var url in new[] { "/builder", "/builder?from=item", "/builder?from=item&on=khong-co", "/builder?on=tra-sen", "/builder?from=review&on=tra-sen", "/builder?from=item&on=%22%3E%3Cx" })
        {
            var plain = await NewVisitor().RawPageAsync(url);
            Assert.DoesNotContain("name=\"from\"", plain);
            Assert.DoesNotContain("name=\"on\"", plain);
        }
    }

    [Fact]
    public async Task A_bad_budget_brings_the_page_back_with_the_item_kept_and_the_next_good_save_returns_to_it()
    {
        var visitor = NewVisitor();
        var bad = Good("item", "tra-sen");
        bad["budget"] = "abc";

        var again = await visitor.PostAsync("/builder", bad);
        var html = await again.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Contains(Hidden("from", "item"), html);
        Assert.Contains(Hidden("on", "tra-sen"), html);

        var good = await visitor.PostAsync("/builder", Good("item", "tra-sen"));
        Assert.Equal("/items/tra-sen#them", good.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task A_bad_budget_does_not_carry_a_made_up_item()
    {
        var bad = Good("item", "khong-co-mon-nay");
        bad["budget"] = "abc";

        var html = await (await NewVisitor().PostAsync("/builder", bad)).Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.DoesNotContain("name=\"from\"", html);
        Assert.DoesNotContain("name=\"on\"", html);
    }

    [Fact]
    public async Task The_same_good_save_twice_returns_to_the_same_item_and_keeps_one_hamper()
    {
        var visitor = NewVisitor();

        var first = await visitor.PostAsync("/builder", Good("item", "tra-sen"));
        var second = await visitor.PostAsync("/builder", Good("item", "tra-sen"));

        Assert.Equal("/items/tra-sen#them", first.Headers.Location?.OriginalString);
        Assert.Equal("/items/tra-sen#them", second.Headers.Location?.OriginalString);
        Assert.Equal(1, await fixture.WithDbAsync(db => db.Hampers.CountAsync(h => h.Token == visitor.HamperToken)));
    }
}
