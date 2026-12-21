using Peekbox.Web.Content;
using Peekbox.Web.Services;

namespace Peekbox.Tests;

// The next date of each occasion (decision 2026-12-21). The numbers for 15/12/2026 are the mockup's (occ.mjs:7-11).
public class OccasionDatesTests
{
    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static readonly OccasionDatesContent Content = OccasionDatesContent.Load(OccasionDatesContent.FilePath);

    private static OccasionDates At(string utc) => new(Content, new BuilderLimits(new FixedClock(DateTimeOffset.Parse(utc))));

    private const string Dec15 = "2026-12-15T05:00:00Z";   // 12:00 in Vietnam

    private static OccasionDay Only(string utc, string id) => Assert.Single(At(utc).For(id));

    [Fact]
    public void Tet_is_the_next_listed_date_with_the_year_name_and_the_days_left()
    {
        var day = Only(Dec15, "tet");
        Assert.Equal(new DateOnly(2027, 2, 6), day.Date);
        Assert.Equal(53, day.DaysLeft);
        Assert.Equal("Tết Đinh Mùi", day.Label);
        Assert.Equal("Còn 53 ngày", day.Left);
    }

    [Theory]
    [InlineData("valentine", 2027, 2, 14, 61)]
    [InlineData("trung-thu", 2027, 9, 15, 274)]
    [InlineData("20-11", 2027, 11, 20, 340)]
    [InlineData("giang-sinh", 2026, 12, 25, 10)]
    public void Each_occasion_has_its_next_day_from_15_December(string id, int y, int m, int d, int left)
    {
        var day = Only(Dec15, id);
        Assert.Equal(new DateOnly(y, m, d), day.Date);
        Assert.Equal(left, day.DaysLeft);
    }

    [Fact]
    public void Women_s_day_page_shows_8_3_and_20_10_nearest_first()
    {
        var days = At(Dec15).For("phu-nu");
        Assert.Equal(new[] { "8/3", "20/10" }, days.Select(d => d.Label));
        Assert.Equal(new[] { new DateOnly(2027, 3, 8), new DateOnly(2027, 10, 20) }, days.Select(d => d.Date));
        Assert.Equal(new[] { 83, 309 }, days.Select(d => d.DaysLeft));
    }

    [Fact]
    public void On_the_day_it_says_today_and_the_day_after_it_moves_to_next_year()
    {
        var onTheDay = Only("2027-02-14T05:00:00Z", "valentine");
        Assert.Equal(0, onTheDay.DaysLeft);
        Assert.Equal("Hôm nay", onTheDay.Left);

        var after = Only("2027-02-15T05:00:00Z", "valentine");
        Assert.Equal(new DateOnly(2028, 2, 14), after.Date);
        Assert.Equal(364, after.DaysLeft);   // not 365: the leap day, 29/02/2028, comes after 14/02
    }

    [Fact]
    public void After_Christmas_the_next_one_is_next_year() =>
        Assert.Equal(new DateOnly(2027, 12, 25), Only("2026-12-31T05:00:00Z", "giang-sinh").Date);

    [Fact]
    public void When_the_tet_list_has_run_out_the_page_has_no_date()
    {
        Assert.Empty(At("2031-01-24T05:00:00Z").For("tet"));
        Assert.Single(At("2031-01-24T05:00:00Z").For("valentine"));
    }

    [Fact]
    public void The_day_changes_at_midnight_in_Vietnam()
    {
        Assert.Equal(1, Only("2027-02-13T16:59:00Z", "valentine").DaysLeft);   // 23:59 on 13/02 in Vietnam
        Assert.Equal(0, Only("2027-02-13T17:00:00Z", "valentine").DaysLeft);   // 00:00 on 14/02
    }

    [Fact]
    public void An_occasion_with_no_date_gives_an_empty_list() => Assert.Empty(At(Dec15).For("nothing"));
}
