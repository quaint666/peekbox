using Peekbox.Web.Navigation;
using Peekbox.Web.Services;

namespace Peekbox.Web.Models.Admin;

// The users screen. Selected is the open person; Creating is the empty form for a new one. Typed is what the form shows when the
// last save was refused (the boxes as typed, never the password); null shows the stored values.
public sealed record AdminUsersViewModel(
    IReadOnlyList<AdminUserRow> Rows, AdminUserRow? Selected, bool Creating, int SignedInId, string? Notice, string? Error,
    IReadOnlyList<string> Problems, AdminUserForm? Typed = null, IReadOnlyList<string>? PasswordProblems = null)
{
    public bool FormOpen => Creating || Selected is not null;

    public string Value(Func<AdminUserForm, string?> typed, string stored) => Typed is { } form ? typed(form) ?? "" : stored;

    public string Link(int id) => SiteLinks.AdminUsersPath + "?user=" + id;
}
