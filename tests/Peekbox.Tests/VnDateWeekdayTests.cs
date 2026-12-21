using Peekbox.Web.Formatting;

namespace Peekbox.Tests;

public class VnDateWeekdayTests
{
    [Theory]
    [InlineData(2027, 2, 6, "thứ Bảy 06/02/2027")]
    [InlineData(2027, 2, 14, "Chủ Nhật 14/02/2027")]
    [InlineData(2027, 2, 8, "thứ Hai 08/02/2027")]
    [InlineData(2027, 2, 9, "thứ Ba 09/02/2027")]
    [InlineData(2027, 2, 10, "thứ Tư 10/02/2027")]
    [InlineData(2027, 2, 11, "thứ Năm 11/02/2027")]
    [InlineData(2027, 2, 12, "thứ Sáu 12/02/2027")]
    public void A_day_is_written_with_its_weekday_in_front(int y, int m, int d, string expected) =>
        Assert.Equal(expected, VnDate.DayWithWeekday(new DateOnly(y, m, d)));
}
