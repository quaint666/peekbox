using System.Text.RegularExpressions;

namespace Peekbox.Tests;

// F31: share on the item page. The block of two buttons is hidden until share.ts runs; there is no Facebook link (H, 2026-12-01).
[Collection(DatabaseCollection.Name)]
public class ShareTests(PeekboxFixture fixture)
{
    [Fact]
    public async Task The_item_page_has_two_buttons_in_a_block_that_waits_for_the_script_and_no_facebook_link()
    {
        var html = await new Visitor(fixture.Client()).PageAsync("/items/tra-sen");

        var block = Regex.Match(html, @"<div class=""item-share""[\s\S]*?</div>").Value;
        Assert.Contains("data-share-url=\"https://localhost/items/tra-sen\"", block);
        Assert.Contains("data-share-title=\"Trà sen · Peekbox\"", block);
        Assert.DoesNotContain("facebook", block, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("role=\"group\" aria-label=\"Chia sẻ món này\" hidden>", block);
        Assert.Contains("<button type=\"button\" class=\"item-share__btn\" data-share-copy hidden>", block);
        Assert.Contains("<button type=\"button\" class=\"item-share__btn\" data-share-system hidden>", block);
        Assert.Matches(@"<script type=""module"" src=""/js/share(\.[a-z0-9]+)?\.js", html);   // fingerprinted once the site is published
    }

    [Fact]
    public async Task The_item_page_describes_itself_for_a_shared_link()
    {
        var html = await new Visitor(fixture.Client()).PageAsync("/items/tra-sen");

        Assert.Contains("<meta property=\"og:title\" content=\"Trà sen · Peekbox\">", html);
        Assert.Contains("<meta property=\"og:url\" content=\"https://localhost/items/tra-sen\">", html);
        Assert.Matches(@"<meta property=""og:image"" content=""https://localhost/images/products/tra-sen\.webp", html);
        Assert.Matches(@"<meta name=""description"" content=""[^""]+""", html);
    }

    [Fact]
    public async Task Every_page_carries_the_toast_for_scripts_and_its_status_line_for_screen_readers()
    {
        var html = await new Visitor(fixture.Client()).PageAsync("/about");

        Assert.Contains("<p class=\"toast\" id=\"toast\" popover=\"manual\" aria-hidden=\"true\"></p>", html);
        Assert.Contains("<p class=\"visually-hidden\" id=\"toast-status\" role=\"status\"></p>", html);
    }

    [Fact]
    public async Task The_shared_address_follows_the_host_the_site_is_served_on()
    {
        await using var other = fixture.Factory.WithWebHostBuilder(_ => { });
        var client = fixture.Client(other);
        client.DefaultRequestHeaders.Host = "peekbox.example";
        var html = await new Visitor(client).PageAsync("/items/tra-sen");

        Assert.Contains("data-share-url=\"https://peekbox.example/items/tra-sen\"", html);
    }
}
