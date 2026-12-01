namespace Peekbox.Web.Models;

// The fields of the budget card, as the browser sends them. Text on purpose: BuilderLimits reads it, so a bad value is a
// warning, not an error page.
public sealed class BuilderForm
{
    public string? Budget { get; set; }

    public string? DeliveryDate { get; set; }

    // A day chip pressed (wave 5): a yyyy-mm-dd that replaces what is typed in the date box. Not the date box's own name, so the two never both come.
    public string? PickDate { get; set; }
}
