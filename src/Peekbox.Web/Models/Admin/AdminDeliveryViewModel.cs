using Peekbox.Web.Services;

namespace Peekbox.Web.Models.Admin;

public sealed record AdminDeliveryViewModel(DateOnly Day, IReadOnlyList<DeliveryWindowGroup> Groups, DateOnly Today)
{
    public int Count => Groups.Sum(g => g.Stops.Count);

    public string DateValue => Day.ToString(BuilderLimits.DateFormat, System.Globalization.CultureInfo.InvariantCulture);
}
