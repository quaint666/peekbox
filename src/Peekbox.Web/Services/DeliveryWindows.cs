using Peekbox.Web.Data;

namespace Peekbox.Web.Services;

// The three delivery windows as the customer reads them (checkout, confirmation), from the checkout mockup.
public static class DeliveryWindows
{
    public static readonly IReadOnlyList<DeliveryWindow> All = [DeliveryWindow.Morning, DeliveryWindow.Afternoon, DeliveryWindow.Evening];

    // The window's hours as the label says them (the calendar file uses these; a test keeps the two in step).
    public static (TimeOnly From, TimeOnly To) Hours(DeliveryWindow window) => window switch
    {
        DeliveryWindow.Morning => (new TimeOnly(8, 0), new TimeOnly(12, 0)),
        DeliveryWindow.Afternoon => (new TimeOnly(13, 0), new TimeOnly(17, 0)),
        DeliveryWindow.Evening => (new TimeOnly(17, 0), new TimeOnly(21, 0)),
        _ => throw new ArgumentOutOfRangeException(nameof(window), window, null),
    };

    public static string Label(DeliveryWindow window) => window switch
    {
        DeliveryWindow.Morning => "Sáng 8:00 – 12:00",
        DeliveryWindow.Afternoon => "Chiều 13:00 – 17:00",
        DeliveryWindow.Evening => "Tối 17:00 – 21:00",
        _ => throw new ArgumentOutOfRangeException(nameof(window), window, null),
    };
}
