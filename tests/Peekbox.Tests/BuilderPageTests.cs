using System.Net;
using System.Text.RegularExpressions;

namespace Peekbox.Tests;

// Step 1 of the builder (/builder, 2026-12-19 redesign, peekbox-builder-final.html): the budget and the delivery date.
[Collection(DatabaseCollection.Name)]
public class BuilderPageTests(PeekboxFixture fixture)
{
    private async Task<string> GetBuilderAsync()
    {
        var response = await fixture.Factory.CreateClient().GetAsync("/builder");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        // Razor encodes Vietnamese letters as entities; decode them to compare text.
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    private static string FormIn(string html)
    {
        var form = Regex.Match(html, @"<form class=""start"" id=""budget-form""[^>]*>([\s\S]*?)</form>");
        Assert.True(form.Success, "no budget form on the page");
        return form.Groups[1].Value;
    }

    [Fact]
    public async Task Builder_has_the_title_the_shared_header_and_footer_and_marks_its_menu_link()
    {
        var html = await GetBuilderAsync();

        Assert.Contains("<html lang=\"vi\">", html);
        Assert.Contains("<footer class=\"site-footer\">", html);
        Assert.Contains("<h1 class=\"start__title\" tabindex=\"-1\">Bạn muốn tặng hộp quà khoảng bao nhiêu tiền, giao vào ngày nào?</h1>", html);
        Assert.Matches(@"<a href=""/builder"" aria-current=""page"">Tạo hộp quà</a>", html);
    }

    // The mockup's three steps; on step 1 nothing is done yet, so none is a link.
    [Fact]
    public async Task The_step_strip_has_the_three_labels_in_order_and_the_first_is_the_current_step()
    {
        var html = await GetBuilderAsync();

        var steps = Regex.Matches(html, @"<li class=""steps__step([^""]*)""><span([^>]*)><i>(\d)</i>([^<]*)</span></li>")
            .Select(m => (Class: m.Groups[1].Value, Attrs: m.Groups[2].Value, Number: m.Groups[3].Value, Label: m.Groups[4].Value)).ToList();

        Assert.Equal(["1 Ngân sách", "2 Chọn món", "3 Xem lại"], steps.Select(s => $"{s.Number} {s.Label}"));
        Assert.Equal((" is-current", " aria-current=\"step\""), (steps[0].Class, steps[0].Attrs));
        Assert.All(steps.Skip(1), s => Assert.Equal(("", ""), (s.Class, s.Attrs)));
        Assert.DoesNotContain("steps__step is-done", html);
    }

    // The seven amounts are buttons that only fill the field (builder-budget.ts); none sends the form and none is
    // marked while the field is empty.
    [Fact]
    public async Task The_seven_quick_amounts_are_plain_buttons_and_none_is_pressed_on_an_empty_field()
    {
        var form = FormIn(await GetBuilderAsync());

        // Written out here on purpose: a test that read the same list would agree with a typo in it.
        var amounts = Regex.Matches(form, @"<button type=""button"" data-amount=""(\d+)"" aria-pressed=""(true|false)"">([^<]*)</button>")
            .Select(m => (m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value)).ToList();
        Assert.Equal(
            [("300000", "false", "300.000đ"), ("500000", "false", "500.000đ"), ("800000", "false", "800.000đ"), ("1000000", "false", "1 triệu"),
             ("2000000", "false", "2 triệu"), ("5000000", "false", "5 triệu"), ("10000000", "false", "10 triệu")],
            amounts);
        Assert.Contains("<div class=\"chips\" id=\"amounts\" role=\"group\" aria-label=\"Chọn nhanh ngân sách\">", form);
        Assert.Contains("<p class=\"start__note\">Ngân sách này gồm cả tiền gói quà.</p>", form);   // owner rule: the budget covers packaging
    }

    [Fact]
    public async Task The_form_posts_to_builder_with_an_empty_budget_and_date_labels_and_an_anti_forgery_token()
    {
        var html = await GetBuilderAsync();
        var form = FormIn(html);

        Assert.Matches(@"<form class=""start"" id=""budget-form"" method=""post"" action=""/builder"" novalidate", html);
        Assert.Contains("name=\"__RequestVerificationToken\"", form);
        Assert.Contains("<input class=\"start__input\" id=\"budget\" name=\"budget\" inputmode=\"numeric\" autocomplete=\"off\" aria-describedby=\"budget-error\" value=\"\">", form);
        Assert.Contains("<input class=\"start__input\" id=\"delivery-date\" name=\"deliveryDate\" inputmode=\"numeric\" autocomplete=\"off\" maxlength=\"10\" placeholder=\"ngày/tháng/năm\" aria-describedby=\"date-error\" value=\"\">", form);
        Assert.Contains("<label class=\"start__label\" for=\"budget\">Ngân sách</label>", form);
        Assert.DoesNotContain("autofocus", form);   // only after "Dùng hộp này" with no date
        Assert.Contains("<label class=\"start__label\" for=\"delivery-date\">Ngày giao</label>", form);
    }

    // The browser presses the first submit button of the form when Enter is pressed in a field: the form has one, the
    // step's own button. Every other button (amounts, days, calendar) is type="button".
    [Fact]
    public async Task Pressing_Enter_in_a_field_means_the_step_button_because_it_is_the_only_submit_button()
    {
        var form = FormIn(await GetBuilderAsync());

        var submits = Regex.Matches(form, @"<button[^>]*type=""submit""[^>]*>([^<]*)</button>").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(["Chọn món cho hộp quà"], submits);
        Assert.Equal(Regex.Matches(form, "<button ").Count, 1 + Regex.Matches(form, @"<button type=""button""").Count);
    }

    // "Hoặc chọn một hộp có sẵn" opens the season's occasion page (plan, 2026-12-19).
    [Fact]
    public async Task The_ready_hamper_link_opens_an_occasion_page()
    {
        var form = FormIn(await GetBuilderAsync());

        Assert.Matches(@"<a class=""start__link"" href=""/dip/[a-z0-9-]+"">Hoặc chọn một hộp có sẵn</a>", form);
    }

    // That link is the one way to the ready hampers from step 1: "Bạn tặng ai?" was dropped (decision 2026-12-19), and an
    // old ?cho= address shows the same plain step.
    [Theory]
    [InlineData("/builder")]
    [InlineData("/builder?cho=gia-dinh")]
    public async Task Step_one_has_no_who_is_it_for_part(string path)
    {
        var html = await new Visitor(fixture.Client()).PageAsync(path);

        Assert.DoesNotContain("Bạn tặng ai?", html);
        Assert.DoesNotContain("Dùng hộp này", html);
        Assert.DoesNotContain("<dialog", html);
    }
}
