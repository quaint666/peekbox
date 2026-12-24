using System.Text.RegularExpressions;

namespace Peekbox.Tests;

// Every card with a photo moves the same way (decision 2026-11-21): one lift, one zoom, one duration, all from tokens.css.
// jsdom and the test host cannot see motion; these read the rules, and how it looks was measured in a browser.
public class CardMotionTests
{
    private static string Css(string file) => File.ReadAllText(Path.Combine(RepoRoot.WebProject, "wwwroot", "css", file));

    private static readonly string[] CardFiles = ["builder.css", "builder-items.css", "components.css", "hamper.css", "home.css", "occasion.css", "blog.css"];

    [Fact]
    public void The_lift_the_zoom_and_the_duration_are_tokens_and_no_card_writes_its_own()
    {
        var tokens = Css("tokens.css");
        Assert.Matches(@"--card-lift:\s*-2px;", tokens);
        Assert.Matches(@"--card-zoom:\s*1\.04;", tokens);
        Assert.Matches(@"--motion-card:\s*200ms;", tokens);

        foreach (var file in CardFiles)
        {
            var css = Css(file);
            // A card's hover transform is the token, never a number of its own (a card was once 1.05 where the others were 1.04).
            Assert.DoesNotMatch(@":hover[^{]*\{[^}]*translateY\(-?\d", css);
            Assert.DoesNotMatch(@":hover[^{]*\{[^}]*scale\(1\.\d", css);
        }
    }

    [Fact]
    public void Every_kind_of_photo_card_is_in_the_shared_hover_and_entrance_rules()
    {
        var components = Css("components.css");
        foreach (var card in new[] { ".occ-card", ".blog-card", ".occasion", ".home-hamper__link" })
        {
            Assert.Contains(card + ":hover", components);
        }

        foreach (var photo in new[] { ".occ-card__photo", ".blog-card__photo", ".occasion__img", ".home-hamper__photo" })
        {
            Assert.Contains(photo, components);
        }

        Assert.Matches(@"\.occasion__img \{ animation: photo-in", components);

        // The first four cards come in one after another, on the lists that have a first row to show.
        Assert.Contains(".blog-list__item:nth-child(-n+4) .blog-card", components);
        Assert.Contains(".occasions__item:nth-child(-n+4) .occasion", components);
        Assert.Contains(".occ-grid li:nth-child(-n+4) .occ-card", components);
    }

    [Fact]
    public void The_builders_item_card_lifts_and_zooms_with_the_same_tokens_only_from_its_photo_or_its_name()
    {
        // Step 2's card (2026-12-20 redesign) follows decision 2026-11-21; "+ Thêm" on the photo does not move it.
        var css = Css("builder-items.css");
        const string trigger = @"\.pick-card:has\(\.item-card__photo:hover, \.item-card__link:hover\)";
        Assert.Matches(trigger + @" \{ transform: translateY\(var\(--card-lift\)\); \}", css);
        Assert.Matches(trigger + @" \.item-card__img \{ transform: scale\(var\(--card-zoom\)\); \}", css);
        Assert.DoesNotMatch(@"\.pick-card:hover", css);
    }

    // The small photo strips (a hamper's items, "Đã xem gần đây") scroll sideways, so their cards do not rise: the photo only
    // zooms inside its frame, and the name takes the link colour.
    [Theory]
    [InlineData("hp-strip", "hamper.css")]
    [InlineData("recent", "item.css")]
    public void A_small_photo_strip_zooms_the_photo_inside_its_frame_and_does_not_lift(string strip, string file)
    {
        var components = Css("components.css");
        Assert.Matches($@"\.{strip}__link:hover \.{strip}__photo[^{{]*\{{ transform: scale\(var\(--card-zoom\)\); \}}", components);
        Assert.DoesNotMatch($@"\.{strip}__link:hover[^{{]*\{{[^}}]*translateY", components);
        Assert.Matches($@"\.{strip}__frame \{{[^}}]*overflow:\s*hidden", Css(file));
        Assert.Matches($@"\.{strip}__link:hover \.{strip}__name \{{ color: var\(--color-primary-text\); \}}", Css(file));
    }

    [Theory]
    [InlineData(".occasion:active")]
    [InlineData(".home-hamper__link:active")]
    public void A_home_page_card_shrinks_when_pressed_on_a_phone(string selector)
    {
        Assert.Contains(selector, Css("components.css"));
    }
}
