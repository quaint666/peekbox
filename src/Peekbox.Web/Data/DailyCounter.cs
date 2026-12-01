namespace Peekbox.Web.Data;

// An anonymous count for the admin's stats (wave 4c): how many times something happened on a day, with no identifier of any visitor, no
// cookie and no address. Today it counts one thing: a cart page that showed the "this item has expired for your date" warning, once
// for each item it named ("expiry_block:<slug>"). Written by one statement that adds one (DailyCounters.AddAsync).
public class DailyCounter
{
    public const int NameMaxLength = 120;

    public DateOnly Day { get; set; }

    public required string Name { get; set; }

    public long Count { get; set; }
}
