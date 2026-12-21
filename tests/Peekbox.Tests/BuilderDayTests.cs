using Peekbox.Web.Content;
using Peekbox.Web.Formatting;

namespace Peekbox.Tests;

public class BuilderDayTests
{
    private static readonly BuilderContent Text = BuilderContent.Load(BuilderContent.FilePath);

    private static readonly DateOnly Today = new(2026, 12, 21);

    [Theory]
    [InlineData(2026, 12, 26, "Thứ Bảy 26/12")]
    [InlineData(2026, 12, 27, "Chủ Nhật 27/12")]
    [InlineData(2027, 1, 6, "Thứ Tư 06/01/2027")]
    public void A_day_is_named_by_its_weekday_and_keeps_its_year_only_when_it_is_another_one(int year, int month, int day, string expected) =>
        Assert.Equal(expected, BuilderDay.Name(Text, new DateOnly(year, month, day), Today));
}
