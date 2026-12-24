using System.Text.RegularExpressions;

namespace Peekbox.Tests;

// A text link that stands on its own has no underline until it is pointed at; a card title is never underlined. The test
// host cannot see layout, so these read the rules.
public class TextLinkTests
{
    private static readonly string CssFolder = Path.Combine(RepoRoot.WebProject, "wwwroot", "css");

    private static string Css(string file) => File.ReadAllText(Path.Combine(CssFolder, file));

    [Theory]
    [InlineData(".cart-link-text")]
    [InlineData(".checkout-link")]
    [InlineData(".soldout-link")]
    [InlineData(".order-link")]
    [InlineData(".rv-link")]
    [InlineData(".not-found__link")]
    [InlineData(".start__link")]
    [InlineData(".pick__link")]
    [InlineData(".item-row__all")]
    [InlineData(".box-panel__clear")]
    [InlineData(".box-pack__change")]
    [InlineData(".hp-others__all")]
    [InlineData(".hero__link")]
    [InlineData(".about-contact a")]
    public void A_standalone_link_is_underlined_only_while_pointed_at(string link)
    {
        var components = Css("components.css");
        var rest = Regex.Match(components, @":is\((?<list>[^)]*)\) \{ text-decoration: none;").Groups["list"].Value;
        var hover = Regex.Match(components, @":is\((?<list>[^)]*)\):hover \{ text-decoration: underline;").Groups["list"].Value;

        Assert.Contains(link, rest.Split(", "));
        Assert.Contains(link, hover.Split(", "));
        // A page's own file is loaded after components.css: an underline at rest there would win.
        foreach (var file in Directory.GetFiles(CssFolder, "*.css"))
        {
            Assert.DoesNotMatch($@"(?m)^\s*{Regex.Escape(link)} \{{[^}}]*text-decoration:\s*underline", File.ReadAllText(file));
        }
    }

    [Theory]
    [InlineData("blog-card__title", "blog.css")]
    [InlineData("post-more__name", "blog.css")]
    [InlineData("item-card__link", "builder.css")]
    [InlineData("item-card__link", "builder-items.css")]
    [InlineData("hp-strip__name", "hamper.css")]
    [InlineData("recent__name", "item.css")]
    public void A_card_title_is_not_underlined_when_pointed_at(string title, string file)
    {
        Assert.DoesNotMatch($@"\.{title}[^{{}}]*\{{[^}}]*text-decoration:\s*underline", Css(file));
    }
}
