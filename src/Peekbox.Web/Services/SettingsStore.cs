using Microsoft.EntityFrameworkCore;
using Peekbox.Web.Data;

namespace Peekbox.Web.Services;

// What the site runs on right now: the shop's contact details, the banner and the orders one window takes.
public sealed record EffectiveSettings(ShopInfo Shop, SeasonBanner? Banner, int OrdersPerWindow);

// The one copy of the settings the Owner edits in the admin (F59). It starts from appsettings.json and the environment (checked at
// start, so a wrong value stops the site as before); the row in ShopSettings, when the Owner has saved one, replaces them. The
// pages ask for the values per request (ShopInfo, CurrentBanner and DeliveryLimit are made from Current), so a save shows at
// once. One copy of the app is assumed (staging runs one): a second copy would show the new values after its next start.
public sealed class SettingsStore(IConfiguration configuration)
{
    private volatile EffectiveSettings _current = new(
        ShopInfo.FromConfiguration(configuration),
        SeasonBanner.Load(configuration["Banner:Occasion"], SeedData.HampersFilePath),
        DeliveryLimit.FromConfiguration(configuration).PerWindow);

    public EffectiveSettings Current => _current;

    // The tests put back what they found.
    public void Replace(EffectiveSettings settings) => _current = settings;

    public void Replace(ShopSettings row)
    {
        _current = new EffectiveSettings(
            new ShopInfo(row.Phone, row.Email, row.Address, row.SupportHours, row.ZaloUrl),
            BannerOf(row.BannerOccasion),
            row.OrdersPerWindow);
    }

    // The banner of a saved occasion; an occasion that has left the content file is no banner (the page must not break).
    private static SeasonBanner? BannerOf(string? occasionId)
    {
        try
        {
            return SeasonBanner.Load(occasionId, SeedData.HampersFilePath);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }
}

// Reads the saved row once when the app starts. The database may be unreachable at that moment (the health check then says 503
// and the site runs on the configuration until the next start); that is logged, not fatal.
public sealed class SettingsLoader(IServiceScopeFactory scopes, SettingsStore store, ILogger<SettingsLoader> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<PeekboxDbContext>();
            if (await db.ShopSettings.AsNoTracking().SingleOrDefaultAsync(s => s.Id == ShopSettings.SingleId, cancellationToken) is { } row)
            {
                store.Replace(row);
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "The saved shop settings could not be read, so the site uses the configuration.");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
