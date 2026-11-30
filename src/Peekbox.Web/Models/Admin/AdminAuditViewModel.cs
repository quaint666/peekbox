using Peekbox.Web.Navigation;
using Peekbox.Web.Services;

namespace Peekbox.Web.Models.Admin;

public sealed record AdminAuditViewModel(AdminAuditFilter Filter, AdminAuditPage Result)
{
    public string ActionKey => Filter.Action ?? "";

    public string UserKey => Filter.UserName ?? "";

    public string PageLink(int page) => SiteLinks.AdminAudit(ActionKey, UserKey, page);
}
