using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Peekbox.Web.Data;

namespace Peekbox.Web.Security.Admin;

// A hash to check a password against when there is no such user, so that answering takes as long as for a real one. Made with the
// same settings as the real hashes (the iteration count above all), once.
public sealed class DummyPasswordHash(IOptions<PasswordHasherOptions> options)
{
    public string Value { get; } = new PasswordHasher<AdminUser>(options).HashPassword(new AdminUser { DisplayName = "-" }, Guid.NewGuid().ToString("N"));
}
