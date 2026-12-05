using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Peekbox.Web.Data;
using Peekbox.Web.Security.Admin;

namespace Peekbox.Web.Services;

public sealed record AdminUserRow(int Id, string UserName, string DisplayName, string Role, bool IsActive, DateTimeOffset CreatedAt, bool TwoStep = false);

// The boxes of the form, as typed. Active is "yes" or "no". UserName and Password are used only when a person is made.
public sealed record AdminUserForm(string? UserName, string? DisplayName, string? Role, string? Active, string? Password);

public enum UserSave { Saved, NotFound, Invalid, LastOwner }

public sealed record UserSaveResult(UserSave Outcome, IReadOnlyList<string> Problems, int Id = 0, string Summary = "");

// The users of the admin (F59; Owner only). Nobody is deleted, only switched off. The last active Owner can never lose the role
// or be switched off: "count the other owners, then write" is guarded by a database lock held until the transaction ends, so two
// owners removing each other at the same moment cannot both win. A new password, role or switch-off counts at once because
// the role and the flag are read from the database on every request (AdminCookieEvents).
public sealed class AdminUsers(PeekboxDbContext db, UserManager<AdminUser> users, TimeProvider clock)
{
    // One number for pg_advisory_xact_lock; its own prefix keeps it clear of the others (delivery days, first owner).
    private const long LockKey = 7_100_000_002;

    public async Task<IReadOnlyList<AdminUserRow>> ListAsync(CancellationToken cancellationToken = default)
    {
        var rows = await (
            from u in db.Users.AsNoTracking()
            join ur in db.UserRoles on u.Id equals ur.UserId into roles
            from ur in roles.DefaultIfEmpty()
            select new { u.Id, u.UserName, u.DisplayName, RoleId = (int?)ur.RoleId, u.IsActive, u.CreatedAt, TwoStep = u.TotpEnabledAt != null })
            .OrderBy(r => r.RoleId).ThenBy(r => r.UserName).ToListAsync(cancellationToken);
        return rows.Select(r => new AdminUserRow(r.Id, r.UserName ?? "", r.DisplayName, RoleOf(r.RoleId), r.IsActive, r.CreatedAt, r.TwoStep)).ToList();
    }

    public async Task<AdminUserRow?> FindAsync(int id, CancellationToken cancellationToken = default) =>
        (await ListAsync(cancellationToken)).FirstOrDefault(u => u.Id == id);

    private static string RoleOf(int? roleId) => AdminRoles.All.FirstOrDefault(r => AdminRoles.Id(r) == roleId) ?? "";

    // id 0 makes a person; another id edits that one (display name, role, on or off).
    public async Task<UserSaveResult> SaveAsync(int id, AdminUserForm form, CancellationToken cancellationToken = default)
    {
        var problems = new List<string>();
        var displayName = AdminInput.Required(form.DisplayName, AdminUser.DisplayNameMaxLength, "Tên hiển thị", problems);
        var role = AdminRoles.All.FirstOrDefault(r => r.Equals(form.Role?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (role is null)
        {
            problems.Add("Chọn một vai trò.");
        }

        var active = form.Active?.Trim().ToLowerInvariant() switch { "yes" => true, "no" => false, _ => (bool?)null };
        if (active is null)
        {
            problems.Add("Chọn trạng thái hoạt động.");
        }

        var userName = "";
        if (id == 0)
        {
            userName = form.UserName?.Trim() ?? "";
            if (userName.Length is < 3 or > AdminUser.UserNameMaxLength)
            {
                problems.Add($"Tên đăng nhập gồm 3 đến {AdminUser.UserNameMaxLength} ký tự.");
            }

            if (string.IsNullOrEmpty(form.Password))
            {
                problems.Add("Nhập mật khẩu cho người mới.");
            }
            else if (form.Password.Length > Security.Admin.AdminSignInExtensions.PasswordMaxLength)
            {
                problems.Add($"Mật khẩu dài tối đa {Security.Admin.AdminSignInExtensions.PasswordMaxLength} ký tự.");
            }
        }

        if (problems.Count > 0)
        {
            return new UserSaveResult(UserSave.Invalid, problems);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({LockKey})", cancellationToken);

        if (id == 0)
        {
            var user = new AdminUser { UserName = userName, DisplayName = displayName, IsActive = active!.Value, CreatedAt = clock.GetUtcNow() };
            var created = await users.CreateAsync(user, form.Password!);
            if (!created.Succeeded)
            {
                return new UserSaveResult(UserSave.Invalid, created.Errors.Select(e => e.Description).ToList());
            }

            db.UserRoles.Add(new IdentityUserRole<int> { UserId = user.Id, RoleId = AdminRoles.Id(role!) });
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new UserSaveResult(UserSave.Saved, [], user.Id, $"{userName} ({AdminRoles.Label(role!)})");
        }

        var current = await db.Users.AsNoTracking().Where(u => u.Id == id)
            .Select(u => new { u.UserName, u.DisplayName, u.IsActive, RoleId = db.UserRoles.Where(ur => ur.UserId == u.Id).Select(ur => (int?)ur.RoleId).FirstOrDefault() })
            .SingleOrDefaultAsync(cancellationToken);
        if (current is null)
        {
            return new UserSaveResult(UserSave.NotFound, []);
        }

        var isActiveOwner = current.IsActive && current.RoleId == AdminRoles.Id(AdminRoles.Owner);
        var staysActiveOwner = active!.Value && role == AdminRoles.Owner;
        if (isActiveOwner && !staysActiveOwner
            && !await db.Users.AnyAsync(u => u.Id != id && u.IsActive && db.UserRoles.Any(ur => ur.UserId == u.Id && ur.RoleId == AdminRoles.Id(AdminRoles.Owner)), cancellationToken))
        {
            return new UserSaveResult(UserSave.LastOwner, []);
        }

        await db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.DisplayName, displayName).SetProperty(u => u.IsActive, active.Value), cancellationToken);
        if (current.RoleId != AdminRoles.Id(role!))
        {
            await db.UserRoles.Where(ur => ur.UserId == id).ExecuteDeleteAsync(cancellationToken);
            db.UserRoles.Add(new IdentityUserRole<int> { UserId = id, RoleId = AdminRoles.Id(role!) });
            await db.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        var changes = new List<string>();
        if (current.DisplayName != displayName) { changes.Add("tên hiển thị"); }
        if (current.RoleId != AdminRoles.Id(role!)) { changes.Add($"vai trò {AdminRoles.Label(RoleOf(current.RoleId))} → {AdminRoles.Label(role!)}"); }
        if (current.IsActive != active.Value) { changes.Add(active.Value ? "bật" : "tắt"); }
        return new UserSaveResult(UserSave.Saved, [], id, changes.Count == 0 ? "" : $"{current.UserName}: {string.Join("; ", changes)}");
    }

    // The Owner types a new password for someone. One UPDATE: the new hash, a new security stamp (every other session of that person
    // ends), and the lock and the count of wrong tries cleared. The password must pass the same rules as a new one.
    public async Task<UserSaveResult> ResetPasswordAsync(int id, string? password, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(password) || password.Length > Security.Admin.AdminSignInExtensions.PasswordMaxLength)
        {
            return new UserSaveResult(UserSave.Invalid, [$"Nhập mật khẩu mới, dài tối đa {Security.Admin.AdminSignInExtensions.PasswordMaxLength} ký tự."]);
        }

        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == id, cancellationToken);
        if (user is null)
        {
            return new UserSaveResult(UserSave.NotFound, []);
        }

        var problems = new List<string>();
        foreach (var validator in users.PasswordValidators)
        {
            var result = await validator.ValidateAsync(users, user, password);
            problems.AddRange(result.Errors.Select(e => e.Description));
        }

        if (problems.Count > 0)
        {
            return new UserSaveResult(UserSave.Invalid, problems);
        }

        var hash = users.PasswordHasher.HashPassword(user, password);
        var stamp = Guid.NewGuid().ToString();
        var rows = await db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(s => s
            .SetProperty(u => u.PasswordHash, hash).SetProperty(u => u.SecurityStamp, stamp)
            .SetProperty(u => u.AccessFailedCount, 0).SetProperty(u => u.LockoutEnd, (DateTimeOffset?)null), cancellationToken);
        return new UserSaveResult(rows == 1 ? UserSave.Saved : UserSave.NotFound, [], id, $"{user.UserName}: mật khẩu mới");
    }
}
