using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Peekbox.Web.Services;

using static Peekbox.Tests.TestDates;

namespace Peekbox.Tests;

// "Bạn tặng ai?" on the builder (wave 5): five tiles that are links, and the ready hampers meant for the people chosen.
[Collection(DatabaseCollection.Name)]
public class WhoForTests(PeekboxFixture fixture)
{
    private static List<string> SeededLabels() =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot.Path, "content", "data", "hampers.json"))).RootElement
            .GetProperty("hampers").EnumerateArray().Select(h => h.GetProperty("for").GetString()!).Distinct().ToList();

    [Fact]
    public void Every_label_of_the_seed_is_in_exactly_one_group_and_no_group_names_a_label_that_is_gone()
    {
        var seeded = SeededLabels();
        var grouped = WhoFor.All.SelectMany(g => g.Labels).ToList();

        Assert.Equal(seeded.Order(), grouped.Order());   // the same labels, each once: a new label with no group fails here
        Assert.Equal(5, WhoFor.All.Count);
        Assert.Equal(WhoFor.All.Count, WhoFor.All.Select(g => g.Id).Distinct().Count());
        Assert.Null(WhoFor.Find("nope"));
        Assert.Null(WhoFor.Find(null));
    }

    private static string Html(string html) => WebUtility.HtmlDecode(html);

    [Fact]
    public async Task A_new_visitor_sees_five_tiles_as_links_and_no_hampers_until_one_is_chosen()
    {
        var html = Html(await new Visitor(fixture.Client()).PageAsync("/builder"));

        var tiles = Regex.Matches(html, @"<a class=""suggest__chip suggest__chip--who"" href=""/builder\?cho=([a-z-]+)#cho-ai""( aria-current=""true"")?>([^<]+)</a>").ToList();
        Assert.Equal(["gia-dinh", "dong-nghiep", "sep-doi-tac", "thay-co", "nguoi-yeu"], tiles.Select(t => t.Groups[1].Value));
        Assert.Equal(["Gia đình, bạn bè", "Đồng nghiệp", "Sếp, đối tác", "Thầy cô", "Người yêu, vợ chồng"], tiles.Select(t => t.Groups[3].Value));
        Assert.All(tiles, t => Assert.False(t.Groups[2].Success));
        Assert.Contains("Chọn người nhận để xem các hộp quà làm sẵn cho họ.", html);
        Assert.DoesNotContain("suggest-card", html);
    }

    [Fact]
    public async Task A_chosen_tile_is_marked_and_shows_only_the_hampers_for_those_people_two_for_each_budget()
    {
        var group = WhoFor.Find("sep-doi-tac")!;
        var html = Html(await new Visitor(fixture.Client()).PageAsync("/builder?cho=sep-doi-tac"));

        Assert.Contains("href=\"/builder?cho=sep-doi-tac#cho-ai\" aria-current=\"true\">Sếp, đối tác</a>", html);
        Assert.Single(Regex.Matches(html, @"aria-current=""true"">[^<]+</a>"));
        var whoFor = Regex.Matches(html, @"<span class=""suggest-card__who suggest-card__who--\w+"">([^<]+)</span>").Select(m => m.Groups[1].Value).ToList();
        Assert.NotEmpty(whoFor);
        Assert.All(whoFor, w => Assert.Contains(w, group.Labels));
        Assert.True(whoFor.Count <= 2 * 7, "two for each of the seven budgets at most");
        Assert.Contains("<ul class=\"suggest__row\" data-row-track tabindex=\"0\" aria-label=\"Hộp quà cho sếp, đối tác\">", html);
        // "Dùng hộp này" is the existing form: it posts to the same address and comes back to the builder.
        Assert.Contains("<input type=\"hidden\" name=\"from\" value=\"builder\">", html);
        Assert.Contains(">Dùng hộp này</button>", html);
    }

    [Theory]
    [InlineData("?cho=")]
    [InlineData("?cho=khong-co")]
    [InlineData("?cho=GIA-DINH")]
    [InlineData("?cho=%3Cscript%3E")]
    public async Task An_id_that_is_not_a_group_marks_nothing_and_shows_no_hampers_and_is_never_an_error(string query)
    {
        var response = await new Visitor(fixture.Client()).GetAsync("/builder" + query);
        var html = Html(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain("aria-current=\"true\">Gia đình", html);
        Assert.DoesNotContain("suggest-card", html);
        Assert.DoesNotContain("<script>", html);
    }

    [Fact]
    public async Task Once_the_items_are_open_the_builder_has_its_own_strip_and_this_one_is_gone()
    {
        var visitor = new Visitor(fixture.Client());
        var saved = await visitor.PostAsync("/builder", new() { ["budget"] = "900000", ["deliveryDate"] = Delivery.ToString("yyyy-MM-dd") });
        Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);

        var html = Html(await visitor.PageAsync("/builder?cho=sep-doi-tac"));

        Assert.DoesNotContain("Bạn tặng ai?", html);
        Assert.DoesNotContain("suggest__chip--who", html);
        Assert.Contains("id=\"goi-y\"", html);   // "Hộp gợi ý", as before
    }

    [Fact]
    public async Task A_hamper_taken_from_a_tile_fills_the_box_like_any_starter_hamper()
    {
        var visitor = new Visitor(fixture.Client());
        var html = Html(await visitor.PageAsync("/builder?cho=thay-co"));
        var slug = Regex.Match(html, @"href=""/hop/([a-z0-9-]+)\?from=builder""").Groups[1].Value;
        Assert.NotEmpty(slug);

        var response = await visitor.PostAsync("/dip/dung-hop", new() { ["slug"] = slug, ["from"] = "builder" });

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/builder", response.Headers.Location?.OriginalString);   // no date yet: back to step 1, where the date is picked
        Assert.Matches(@"Đã thêm \d+ món từ hộp “", Html(await visitor.PageAsync("/builder")));

        // The box has items now, though the date is still missing: the tiles are gone (a started box is changed from its own screen).
        var again = Html(await visitor.PageAsync("/builder?cho=thay-co"));
        Assert.DoesNotContain("Bạn tặng ai?", again);
        Assert.DoesNotContain("suggest-card", again);
    }
}
