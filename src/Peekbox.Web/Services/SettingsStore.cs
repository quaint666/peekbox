using Microsoft.EntityFrameworkCore;
using Peekbox.Web.Data;

namespace Peekbox.Web.Services;

// The general delivery rule: how many days ahead, and the time after which an order counts as the next day's (null: no such time).
public sealed record DeliveryRuleInfo(int MinDaysAhead, TimeOnly? Cutoff)
{
    // What the site did before the rule could be edited: from tomorrow, no time of day.
    public static readonly DeliveryRuleInfo Default = new(1, null);
}

// A campaign as the site uses it (wave 4a): the line to show, its accent, its dates and the last delivery day it allows.
public sealed record CampaignInfo(int Id, string OccasionId, string Name, string BannerText, DateOnly Start, DateOnly End, DateOnly? DeliverUntil, string Accent)
{
    public bool RunsOn(DateOnly day) => Start <= day && day <= End;
}

// What the site runs on right now: the shop's contact details, the banner, the orders one window takes and the delivery rule.
public sealed record EffectiveSettings(ShopInfo Shop, SeasonBanner? Banner, int OrdersPerWindow, DeliveryRuleInfo Rule, IReadOnlyList<CampaignInfo> Campaigns);

// The one copy of the settings the Owner edits in the admin (F59). It starts from appsettings.json and the environment (checked at
// start, so a wrong value stops the site as before); the row in ShopSettings, when the Owner has saved one, replaces them. The
// pages ask for the values per request (ShopInfo, CurrentBanner and DeliveryLimit are made from Current), so a save shows at
// once. One copy of the app is assumed (each stack runs one): a second copy would show the new values after its next start.
public sealed class SettingsStore(IConfiguration configuration)
{
    private volatile EffectiveSettings _current = new(
        ShopInfo.FromConfiguration(configuration),
        SeasonBanner.Load(configuration["Banner:Occasion"], SeedData.HampersFilePath),
        DeliveryLimit.FromConfiguration(configuration).PerWindow,
        DeliveryRuleInfo.Default,
        []);

    private readonly SemaphoreSlim _refreshing = new(1, 1);

    public EffectiveSettings Current => _current;

    // After a save: reads the saved rows again and puts them in (one of the Replace methods). One at a time, or two saves at the
    // same moment could write over each other's part, or put an older reading in after a newer one.
    public async Task RefreshAsync<T>(Func<CancellationToken, Task<T>> read, Action<T> apply, CancellationToken cancellationToken = default)
    {
        await _refreshing.WaitAsync(cancellationToken);
        try
        {
            apply(await read(cancellationToken));
        }
        finally
        {
            _refreshing.Release();
        }
    }

    // The tests put back what they found.
    public void Replace(EffectiveSettings settings) => _current = settings;

    public void Replace(ShopSettings row)
    {
        _current = _current with
        {
            Shop = new ShopInfo(row.Phone, row.Email, row.Address, row.SupportHours, row.ZaloUrl),
            Banner = BannerOf(row.BannerOccasion),
            OrdersPerWindow = row.OrdersPerWindow,
        };
    }

    // The campaign running on a day: of those whose dates include it, the one that started last (the newest decision wins).
    public CampaignInfo? RunningOn(DateOnly day) => _current.Campaigns.Where(c => c.RunsOn(day)).OrderByDescending(c => c.Start).ThenByDescending(c => c.Id).FirstOrDefault();

    // The banner of a day. Once any campaign exists the campaigns decide (none running means no banner); until the first one is made,
    // the banner of the configuration (Banner__Occasion, or what Settings saved before campaigns) goes on as before.
    public SeasonBanner? BannerOn(DateOnly day)
    {
        var settings = _current;
        if (settings.Campaigns.Count == 0)
        {
            return settings.Banner;
        }

        return RunningOn(day) is { } campaign && Occasions.Value.TryGetValue(campaign.OccasionId, out var occasion)
            ? new SeasonBanner(campaign.OccasionId, occasion.Name, occasion.Chip, campaign.Accent, campaign.BannerText)
            : null;
    }

    public void Replace(IReadOnlyList<Campaign> rows) =>
        _current = _current with { Campaigns = rows.Select(c => new CampaignInfo(c.Id, c.OccasionId, c.Name, c.BannerText, c.StartDate, c.EndDate, c.DeliverUntil, c.Accent)).ToList() };

    // The occasions of the content file, read once (the file does not change while the site runs).
    public static readonly Lazy<IReadOnlyDictionary<string, SeedOccasion>> Occasions =
        new(() => SeedData.LoadHampers(SeedData.HampersFilePath).Occasions.ToDictionary(o => o.Id));

    public void Replace(DeliveryRule row) => _current = _current with { Rule = new DeliveryRuleInfo(row.MinDaysAhead, row.CutoffTime) };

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

            var campaigns = await db.Campaigns.AsNoTracking().ToListAsync(cancellationToken);
            if (campaigns.Count > 0)
            {
                store.Replace(campaigns);
            }

            if (await db.DeliveryRules.AsNoTracking().SingleOrDefaultAsync(r => r.Id == DeliveryRule.SingleId, cancellationToken) is { } rule)
            {
                store.Replace(rule);
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "The saved shop settings could not be read, so the site uses the configuration.");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
