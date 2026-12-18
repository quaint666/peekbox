using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Peekbox.Web.Content;

namespace Peekbox.Tests;

public class HomeContentTests
{
    private static readonly HomeContent Content = HomeContent.Load(HomeContent.FilePath);

    [Fact]
    public void The_home_text_has_the_blocks_the_design_shows()
    {
        Assert.Equal(3, Content.TitleLines.Count);
        Assert.Equal(3, Content.Commitments.Count);
        Assert.Equal(6, Content.Occasions.Count);
        Assert.Contains(Content.Occasions, o => o.Id == Content.SeasonOccasion);
    }

    // The dots sit on the featured hamper's own items, each once, inside its photo.
    [Fact]
    public void The_featured_hamper_exists_and_its_dots_name_its_items()
    {
        var hampers = JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot.Path, "content", "data", "hampers.json")))!["hampers"]!.AsArray();
        var hamper = hampers.Single(h => h!["slug"]!.GetValue<string>() == Content.Featured.Hamper)!;
        var items = hamper["items"]!.AsArray().Select(i => i!["item"]!.GetValue<string>()).Order();
        Assert.Equal(items, Content.Featured.Dots.Select(d => d.Item).Order());
        Assert.All(Content.Featured.Dots, d => { Assert.InRange(d.X, 0, 100); Assert.InRange(d.Y, 0, 100); });
    }

    [Fact]
    public void Every_commitment_picture_exists_in_the_images_folder()
    {
        var folder = Path.Combine(RepoRoot.WebProject, "wwwroot", "images", "home");

        Assert.All(Content.Commitments.SelectMany(c => new[] { c.Image, c.PhoneImage }), name =>
            Assert.True(File.Exists(Path.Combine(folder, name)), $"home.json names the picture \"{name}\" but {folder} has no such file"));
    }

    [Fact]
    public void Every_occasion_accent_has_a_css_rule_that_sets_its_colour()
    {
        // The page turns the accent into a CSS class (.occasion--tet and so on). home.css is the one place that
        // says which accents exist; an accent without a rule would show a card with no chip colour, no dot and no arrow colour.
        var css = File.ReadAllText(Path.Combine(RepoRoot.WebProject, "wwwroot", "css", "home.css"));

        Assert.All(Content.Occasions, o =>
            Assert.True(
                Regex.IsMatch(css, $@"\.occasion--{Regex.Escape(o.Accent)}\s*\{{[^}}]*--occasion-color\s*:"),
                $"home.json has the accent \"{o.Accent}\" but home.css has no .occasion--{o.Accent} rule that sets --occasion-color"));
    }

    // The card colour is the accent in light mode and the lighter ink in dark mode, so it is written in three places of
    // tokens.css (light, and the two dark blocks) and the dark ones must not be forgotten (decision 2026-11-20).
    [Fact]
    public void Every_occasion_accent_has_its_card_colour_in_light_and_in_both_dark_blocks()
    {
        var tokens = File.ReadAllText(Path.Combine(RepoRoot.WebProject, "wwwroot", "css", "tokens.css"));
        var css = File.ReadAllText(Path.Combine(RepoRoot.WebProject, "wwwroot", "css", "home.css"));

        Assert.All(Content.Occasions, o =>
        {
            var token = $"--occasion-card-{o.Accent}";
            Assert.Equal(3, Regex.Matches(tokens, $@"{Regex.Escape(token)}\s*:").Count);
            Assert.Contains($"var({token})", css);
        });
    }

    [Fact]
    public void Every_occasion_photo_exists_in_the_images_folder()
    {
        // The photo is named in home.json; a typo would show a broken image, so the file must be there.
        var folder = Path.Combine(RepoRoot.WebProject, "wwwroot", "images", "occasions");

        Assert.All(Content.Occasions, o =>
            Assert.True(File.Exists(Path.Combine(folder, o.Image)), $"home.json names the photo \"{o.Image}\" but {folder} has no such file"));
    }

    [Fact]
    public void No_home_text_is_empty_or_an_unfilled_placeholder()
    {
        var texts = new List<string>
        {
            Content.Lead, Content.PrimaryButton, Content.HampersLink, Content.Featured.Hamper, Content.Featured.ImageAlt, Content.TotalLabel,
            Content.SeasonOccasion, Content.HampersTitle, Content.HampersText, Content.HampersAll, Content.PreviousLabel, Content.NextLabel,
            Content.OccasionsTitle, Content.OccasionCount, Content.ReviewsTitle,
        };
        texts.AddRange(Content.TitleLines);
        texts.AddRange(Content.CommitmentsTitleLines);
        texts.AddRange(Content.Commitments.SelectMany(c => new[] { c.Title, c.Text, c.Image, c.PhoneImage, c.Alt }));
        texts.AddRange(Content.Occasions.SelectMany(o => new[] { o.Name, o.Accent, o.Chip, o.Image }));

        Assert.All(texts, text =>
        {
            Assert.False(string.IsNullOrWhiteSpace(text));
            Assert.DoesNotContain("[", text);
        });
    }

    [Fact]
    public void A_missing_key_stops_the_load_instead_of_leaving_a_null()
    {
        var original = File.ReadAllText(HomeContent.FilePath);
        var keys = JsonNode.Parse(original)!.AsObject().Select(pair => pair.Key).Where(key => !key.StartsWith('_')).ToList();
        Assert.NotEmpty(keys);

        foreach (var key in keys)
        {
            var node = JsonNode.Parse(original)!.AsObject();
            node.Remove(key);
            Assert.Throws<JsonException>(() => HomeContent.Parse(node.ToJsonString()));
        }
    }

    [Theory]
    [InlineData("commitments")]
    [InlineData("occasions")]
    public void A_missing_key_inside_a_card_stops_the_load(string list)
    {
        var node = JsonNode.Parse(File.ReadAllText(HomeContent.FilePath))!.AsObject();
        var firstCard = node[list]!.AsArray()[0]!.AsObject();
        var keys = firstCard.Select(pair => pair.Key).ToList();

        foreach (var key in keys)
        {
            var copy = JsonNode.Parse(node.ToJsonString())!.AsObject();
            copy[list]!.AsArray()[0]!.AsObject().Remove(key);
            Assert.Throws<JsonException>(() => HomeContent.Parse(copy.ToJsonString()));
        }
    }

    [Fact]
    public void The_stand_alone_links_are_big_enough()
    {
        // The links must be 24 px tall (WCAG 2.5.8).
        var css = Path.Combine(RepoRoot.WebProject, "wwwroot", "css");
        Assert.Matches(@"\.item-card__link\s*\{[^}]*min-height:\s*24px", File.ReadAllText(Path.Combine(css, "builder.css")));
        Assert.Matches(@"\.hamper__link\s*\{[^}]*min-height:\s*24px", File.ReadAllText(Path.Combine(css, "occasion.css")));
    }

    // The home page and the occasion page name an occasion from two files (content/data/home.json and hampers.json); one said
    // "8/3" and the other "8/3 và 20/10" for the same id. Name, chip and accent must be the same text in both.
    [Fact]
    public void An_occasion_has_the_same_name_chip_and_accent_on_the_home_page_and_on_its_own_page()
    {
        var hampers = JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot.Path, "content", "data", "hampers.json")))!["occasions"]!.AsArray();
        Assert.Equal(Content.Occasions.Count, hampers.Count);
        foreach (var occasion in Content.Occasions)
        {
            var own = hampers.Single(o => o!["id"]!.GetValue<string>() == occasion.Id)!;
            Assert.Equal(own["name"]!.GetValue<string>(), occasion.Name);
            Assert.Equal(own["chip"]!.GetValue<string>(), occasion.Chip);
            Assert.Equal(own["accent"]!.GetValue<string>(), occasion.Accent);
        }
    }
}
