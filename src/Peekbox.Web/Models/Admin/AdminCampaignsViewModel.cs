using Peekbox.Web.Data;
using Peekbox.Web.Navigation;
using Peekbox.Web.Services;

namespace Peekbox.Web.Models.Admin;

public sealed record AdminCampaignsViewModel(
    IReadOnlyList<AdminCampaignRow> Rows, Campaign? Selected, bool Creating, DateOnly Today, string? Notice, IReadOnlyList<string> Problems, AdminCampaignForm? Typed = null)
{
    public bool FormOpen => Creating || Selected is not null;

    public string Value(Func<AdminCampaignForm, string?> typed, string stored) => Typed is { } form ? typed(form) ?? "" : stored;

    public string Link(int id) => SiteLinks.AdminCampaignsPath + "?campaign=" + id;
}
