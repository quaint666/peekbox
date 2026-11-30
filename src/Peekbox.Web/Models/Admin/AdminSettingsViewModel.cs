using Peekbox.Web.Services;

namespace Peekbox.Web.Models.Admin;

// The settings screen. Typed is what the form shows when the last save was refused (the boxes as typed); null shows what the
// site runs on now.
public sealed record AdminSettingsViewModel(
    EffectiveSettings Current, IReadOnlyList<(string Id, string Name)> Occasions, string? Notice, IReadOnlyList<string> Problems, AdminSettingsForm? Typed = null)
{
    public string Value(Func<AdminSettingsForm, string?> typed, string stored) => Typed is { } form ? typed(form) ?? "" : stored;
}
