namespace Peekbox.Web.Data;

// The settings the Owner edits in the admin (F59): the shop's contact details, which occasion's banner shows, and how many orders
// one delivery window takes. At most one row (Id 1). With no row the site uses the values of appsettings.json and the
// environment (Shop__*, Banner__Occasion, Delivery__OrdersPerWindow); once the Owner has saved, the row wins over them.
public class ShopSettings
{
    public const int SingleId = 1;

    public int Id { get; set; } = SingleId;

    public required string Phone { get; set; }

    public required string Email { get; set; }

    public required string Address { get; set; }

    public required string SupportHours { get; set; }

    public required string ZaloUrl { get; set; }

    // An occasion id from content/data/hampers.json, or null for no banner.
    public string? BannerOccasion { get; set; }

    public int OrdersPerWindow { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}
