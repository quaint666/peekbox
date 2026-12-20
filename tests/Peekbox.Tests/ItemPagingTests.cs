using Peekbox.Web.Services;

namespace Peekbox.Tests;

// A grid of step 2 shows 24 items, "Xem thêm" 24 more (decision 2026-12-20). Sizes with one, two and three digits
// (user 2026-12-20: "test with single digit, double digit and triple digit number of items"); the numbers are written out.
public class ItemPagingTests
{
    [Theory]
    //          total, asked n, shown, "Xem thêm" brings
    [InlineData(0, null, 0, 0)]
    [InlineData(1, null, 1, 0)]
    [InlineData(9, null, 9, 0)]
    [InlineData(23, null, 23, 0)]
    [InlineData(24, null, 24, 0)]
    [InlineData(25, null, 24, 1)]
    [InlineData(47, null, 24, 23)]
    [InlineData(48, null, 24, 24)]
    [InlineData(49, null, 24, 24)]
    [InlineData(49, 48, 48, 1)]
    [InlineData(99, 72, 72, 24)]
    [InlineData(100, 96, 96, 4)]
    [InlineData(125, 120, 120, 5)]
    [InlineData(125, 144, 125, 0)]
    public void Shows_whole_pages_and_says_how_many_more(int total, int? asked, int shown, int next)
    {
        Assert.Equal(shown, ItemPaging.Shown(total, asked));
        Assert.Equal(next, ItemPaging.Next(total, ItemPaging.Shown(total, asked)));
    }

    // What the address may say: n is rounded up to whole pages and never past the pages the items fill; nothing, zero, a
    // negative or a huge n is safe.
    [Theory]
    [InlineData(125, null, 24)]
    [InlineData(125, 0, 24)]
    [InlineData(125, -24, 24)]
    [InlineData(125, 1, 24)]
    [InlineData(125, 30, 48)]
    [InlineData(125, 9999, 144)]
    [InlineData(125, int.MaxValue, 144)]
    [InlineData(27, 9999, 48)]
    [InlineData(0, 9999, 24)]
    public void The_limit_the_links_carry_is_whole_pages_that_the_items_fill(int total, int? asked, int limit)
    {
        Assert.Equal(limit, ItemPaging.Limit(total, asked));
    }
}
