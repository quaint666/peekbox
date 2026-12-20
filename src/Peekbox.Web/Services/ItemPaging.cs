namespace Peekbox.Web.Services;

// A grid of step 2 shows 24 items, and "Xem thêm" 24 more each time (decision 2026-12-20). How many are shown is in the
// address (?n=48), so a reload, Back and a link keep it. The rows of "Tất cả" are never paged.
public static class ItemPaging
{
    public const int PageSize = 24;

    // The n that links carry for `total` items when the address asked for `asked`: whole pages, at least one, and no
    // more pages than the items fill. A missing, zero, negative or unreadable n is one page; 30 rounds up to 48; 9999
    // with 125 items is 144.
    public static int Limit(int total, int? asked)
    {
        var askedPages = asked is > 0 ? (int)Math.Min(int.MaxValue / PageSize, (asked.Value + (long)PageSize - 1) / PageSize) : 1;
        var neededPages = Math.Max(1, (total + PageSize - 1) / PageSize);
        return Math.Min(askedPages, neededPages) * PageSize;
    }

    // How many cards that shows.
    public static int Shown(int total, int? asked) => Math.Min(total, Limit(total, asked));

    // How many more "Xem thêm" brings: a full page, or what is left.
    public static int Next(int total, int shown) => Math.Max(0, Math.Min(PageSize, total - shown));
}
