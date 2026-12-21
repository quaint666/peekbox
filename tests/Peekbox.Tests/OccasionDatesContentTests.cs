using Peekbox.Web.Content;

namespace Peekbox.Tests;

public class OccasionDatesContentTests
{
    private static string Shipped => File.ReadAllText(OccasionDatesContent.FilePath);

    private static string Good(string replaceThis = "", string with = "") =>
        replaceThis == "" ? Shipped : Shipped.Replace(replaceThis, with);

    private static void Refused(string json, string mention)
    {
        var path = Path.Combine(Path.GetTempPath(), $"occasion-dates-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, json);
        try
        {
            var error = Assert.ThrowsAny<Exception>(() => OccasionDatesContent.Load(path));
            Assert.Contains(mention, error.Message);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void The_shipped_file_loads() => Assert.NotEmpty(OccasionDatesContent.Load(OccasionDatesContent.FilePath).Tet);

    // The smoke alarm: it goes red a year before a list runs out, so someone adds the next years in time.
    [Fact]
    public void Each_lunar_list_reaches_at_least_a_year_ahead()
    {
        var content = OccasionDatesContent.Load(OccasionDatesContent.FilePath);
        var limit = TestDates.TodayInVietnam.AddYears(1);
        Assert.True(content.Tet[^1] >= limit,
            $"occasion-dates.json: the Tết dates end at {content.Tet[^1]:dd/MM/yyyy}. Add the next years (check each on a Vietnamese lunar calendar).");
        Assert.True(content.TrungThu[^1] >= limit,
            $"occasion-dates.json: the Trung thu dates end at {content.TrungThu[^1]:dd/MM/yyyy}. Add the next years (check each on a Vietnamese lunar calendar).");
    }

    [Fact]
    public void An_unknown_occasion_id_is_refused() => Refused(Good("\"occasion\": \"valentine\"", "\"occasion\": \"easter\""), "easter");

    [Fact]
    public void A_day_that_does_not_exist_is_refused() => Refused(Good("\"14/02\"", "\"30/02\""), "30/02");

    [Fact]
    public void A_leap_day_is_refused() => Refused(Good("\"14/02\"", "\"29/02\""), "29/02");

    [Fact]
    public void A_lunar_list_out_of_order_is_refused() =>
        Refused(Good("\"2027-02-06\", \"2028-01-26\"", "\"2028-01-26\", \"2027-02-06\""), "order");

    [Fact]
    public void An_empty_lunar_list_is_refused() => Refused(System.Text.RegularExpressions.Regex.Replace(Shipped, "\"tet\": \\[[^\\]]*\\]", "\"tet\": []"), "tet");

    [Fact]
    public void A_bad_lunar_date_is_refused() => Refused(Good("\"2027-02-06\"", "\"2027-02-31\""), "2027-02-31");

    [Fact]
    public void A_missing_text_key_is_refused() => Refused(Good("\"left\":", "\"gone\":"), "left");
}
