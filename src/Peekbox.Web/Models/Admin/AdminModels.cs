using Peekbox.Web.Security.Admin;

namespace Peekbox.Web.Models.Admin;

// The sign-in page (F56). Error is the red box; Locked is the same box when the account is locked (the button is off
// then, as in mockup state 15). The user name is kept after an error, the password never.
public sealed record AdminLoginViewModel(string UserName, string? Error, string? ReturnUrl, bool Locked, string? Notice = null);

// What the account page shows (F68 and the account screen): who is signed in, and the outcome of the last form.
public sealed record AdminAccountViewModel(string DisplayName, string RoleLabel, string UserName, string? PasswordError, string? Notice, TwoStepState? TwoStep = null, string? TwoStepError = null);

// The account chip (sidebar, and the phone's menu): initials, name, role.
public sealed record AdminChipViewModel(string Initials, string DisplayName, string RoleLabel);

// The second step of the sign-in (wave 4c): Pending is the protected box that goes back with the code.
public sealed record AdminCodeViewModel(string Pending, string? Error, bool Locked);

// The 2-step card of the account page: Available is whether the server has the key; Enabled and EnabledAt are the person's own state.
public sealed record TwoStepState(bool IsOwner, bool Available, bool Enabled, DateTimeOffset? EnabledAt, int RecoveryLeft);

// The page that shows the key to type into an authenticator app, and the form that brings the first code back.
public sealed record AdminSetupViewModel(TotpSetup Setup, string? Error);

// The recovery codes, shown once.
public sealed record AdminCodesViewModel(IReadOnlyList<string> Codes);
