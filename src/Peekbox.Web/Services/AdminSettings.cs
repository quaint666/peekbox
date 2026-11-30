using Microsoft.EntityFrameworkCore;
using Npgsql;
using Peekbox.Web.Data;

namespace Peekbox.Web.Services;

// The boxes of the settings form, as typed.
public sealed record AdminSettingsForm(string? Phone, string? Email, string? Address, string? SupportHours, string? ZaloUrl, string? BannerOccasion, string? OrdersPerWindow);

public sealed record SettingsSaveResult(bool Saved, IReadOnlyList<string> Problems, string Summary = "");

// The settings of the admin (F59; Owner only): the five contact details, the banner and the orders a window takes. The number is
// checked here, when it is saved, as the owner asked (before, a wrong value stopped the site at start).
public sealed class AdminSettings(PeekboxDbContext db, SettingsStore store, TimeProvider clock)
{
    public const int MaxOrdersPerWindow = 1000;

    public EffectiveSettings Current => store.Current;

    public static IReadOnlyList<(string Id, string Name)> Occasions() =>
        SeedData.LoadHampers(SeedData.HampersFilePath).Occasions.Select(o => (o.Id, o.Name)).ToList();

    public async Task<SettingsSaveResult> SaveAsync(AdminSettingsForm form, CancellationToken cancellationToken = default)
    {
        var problems = new List<string>();
        var phone = AdminInput.Required(form.Phone, 30, "Số điện thoại", problems);
        if (phone.Length > 0 && (phone.Count(char.IsAsciiDigit) < 8 || !phone.All(c => char.IsAsciiDigit(c) || c is ' ' or '.' or '-' or '+' or '(' or ')')))
        {
            problems.Add("Số điện thoại gồm ít nhất 8 chữ số, có thể có khoảng trắng và + - . ( ).");
        }

        var email = AdminInput.Required(form.Email, 120, "Email", problems);
        if (email.Length > 0 && (email.Any(char.IsWhiteSpace) || email.Count(c => c == '@') != 1 || email.StartsWith('@') || email.EndsWith('@') || !email.Split('@')[1].Contains('.')))
        {
            problems.Add("Email chưa đúng dạng ten@ten-mien.vn.");
        }

        var address = AdminInput.Required(form.Address, 200, "Địa chỉ", problems);
        var hours = AdminInput.Required(form.SupportHours, 60, "Giờ hỗ trợ", problems);
        var zalo = AdminInput.Required(form.ZaloUrl, 200, "Liên kết Zalo", problems);
        if (zalo.Length > 0 && (!Uri.TryCreate(zalo, UriKind.Absolute, out var zaloUri) || zaloUri.Scheme != Uri.UriSchemeHttps || zalo.Any(char.IsWhiteSpace)))
        {
            problems.Add("Liên kết Zalo phải bắt đầu bằng https://, ví dụ https://zalo.me/0901234567.");
        }

        string? occasion = null;
        if (!string.IsNullOrWhiteSpace(form.BannerOccasion))
        {
            occasion = Occasions().Select(o => o.Id).FirstOrDefault(id => id == form.BannerOccasion.Trim());
            if (occasion is null)
            {
                problems.Add("Chọn dịp cho biểu ngữ từ danh sách, hoặc chọn không có biểu ngữ.");
            }
        }

        var perWindow = AdminInput.Number(form.OrdersPerWindow, 1, MaxOrdersPerWindow);
        if (perWindow is null)
        {
            problems.Add($"Số đơn mỗi khung giờ giao là số nguyên từ 1 đến {AdminInput.Thousands(MaxOrdersPerWindow)}.");
        }

        if (problems.Count > 0)
        {
            return new SettingsSaveResult(false, problems);
        }

        var now = clock.GetUtcNow();
        var window = (int)perWindow!.Value;
        var was = store.Current;
        var changed = new List<string>();
        if (phone != was.Shop.Phone) { changed.Add("điện thoại"); }
        if (email != was.Shop.Email) { changed.Add("email"); }
        if (address != was.Shop.Address) { changed.Add("địa chỉ"); }
        if (hours != was.Shop.SupportHours) { changed.Add("giờ hỗ trợ"); }
        if (zalo != was.Shop.ZaloUrl) { changed.Add("Zalo"); }
        if (occasion != was.Banner?.OccasionId) { changed.Add("biểu ngữ"); }
        if (window != was.OrdersPerWindow) { changed.Add($"số đơn mỗi khung giờ {was.OrdersPerWindow} → {window}"); }
        async Task<int> UpdateAsync() => await db.ShopSettings.Where(s => s.Id == ShopSettings.SingleId).ExecuteUpdateAsync(s => s
            .SetProperty(r => r.Phone, phone).SetProperty(r => r.Email, email).SetProperty(r => r.Address, address)
            .SetProperty(r => r.SupportHours, hours).SetProperty(r => r.ZaloUrl, zalo).SetProperty(r => r.BannerOccasion, occasion)
            .SetProperty(r => r.OrdersPerWindow, window).SetProperty(r => r.UpdatedAt, now), cancellationToken);

        // The first save makes the row. Two first saves at the same moment: one insert wins, the other finds the row and updates it.
        if (await UpdateAsync() == 0)
        {
            var row = new ShopSettings { Phone = phone, Email = email, Address = address, SupportHours = hours, ZaloUrl = zalo, BannerOccasion = occasion, OrdersPerWindow = window, UpdatedAt = now };
            db.ShopSettings.Add(row);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                db.Entry(row).State = EntityState.Detached;
                await UpdateAsync();
            }
        }

        store.Replace(await db.ShopSettings.AsNoTracking().SingleAsync(s => s.Id == ShopSettings.SingleId, cancellationToken));
        return new SettingsSaveResult(true, [], changed.Count == 0 ? "không đổi" : string.Join("; ", changed));
    }
}
