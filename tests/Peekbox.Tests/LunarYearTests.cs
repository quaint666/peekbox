using Peekbox.Web.Formatting;

namespace Peekbox.Tests;

public class LunarYearTests
{
    [Theory]
    [InlineData(2027, "Đinh Mùi")]
    [InlineData(2028, "Mậu Thân")]
    [InlineData(2029, "Kỷ Dậu")]
    [InlineData(2030, "Canh Tuất")]
    [InlineData(2031, "Tân Hợi")]
    [InlineData(2032, "Nhâm Tý")]
    [InlineData(1984, "Giáp Tý")]
    public void The_year_name_follows_the_sixty_year_rule(int year, string name) => Assert.Equal(name, LunarYear.Name(year));
}
