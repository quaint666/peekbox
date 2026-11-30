namespace Peekbox.Web.Data;

// A season campaign (wave 4a, mockup 04, reduced as the owner chose): one occasion with its dates. While today is inside Start and End
// the site shows the campaign's banner line over the home page and the builder, in its accent; no switch to turn by hand. DeliverUntil,
// when set, is the last delivery day customers can pick while the campaign runs. The suggested boxes of the mockup stay in
// content/data/hampers.json (not edited here).
public class Campaign
{
    public const int NameMaxLength = 100;

    public const int BannerMaxLength = 200;

    public int Id { get; set; }

    // An occasion id from content/data/hampers.json ("tet", "20-11"...).
    public required string OccasionId { get; set; }

    public required string Name { get; set; }

    public required string BannerText { get; set; }

    public DateOnly StartDate { get; set; }

    public DateOnly EndDate { get; set; }

    public DateOnly? DeliverUntil { get; set; }

    // One of the six accents of components.css ("tet", "teachers", "women", "valentine", "midautumn", "christmas").
    public required string Accent { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}
