using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Peekbox.Web.Data;
using Peekbox.Web.Services;

namespace Peekbox.Tests;

// After a save the SettingsStore reads the saved rows again. One such reading runs at a time (SettingsStore.RefreshAsync), so two
// saves at the same moment cannot write over each other's part, or put an older reading in after a newer one.
[Collection(DatabaseCollection.Name)]
public class SettingsStoreTests(PeekboxFixture fixture)
{
    private SettingsStore NewStore() => new(fixture.Factory.Services.GetRequiredService<IConfiguration>());

    [Fact]
    public async Task A_second_reading_starts_only_after_the_first_is_put_in()
    {
        var store = NewStore();
        var firstRead = new TaskCompletionSource<int>();
        var order = new List<string>();

        var first = store.RefreshAsync(_ => firstRead.Task, n => order.Add($"put {n}"), TestContext.Current.CancellationToken);
        var second = store.RefreshAsync(_ => { order.Add("second read"); return Task.FromResult(2); }, n => order.Add($"put {n}"), TestContext.Current.CancellationToken);
        Assert.Empty(order);

        firstRead.SetResult(1);
        await Task.WhenAll(first, second);

        Assert.Equal(["put 1", "second read", "put 2"], order);
    }

    [Fact]
    public async Task A_reading_that_fails_does_not_stop_the_next()
    {
        var store = NewStore();
        var put = 0;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            store.RefreshAsync<int>(_ => throw new InvalidOperationException("no database"), n => put = n, TestContext.Current.CancellationToken));
        await store.RefreshAsync(_ => Task.FromResult(3), n => put = n, TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Equal(3, put);
    }

    // Each of the three screens that save into the store waits while another reading is under way. A database of its own.
    [Theory]
    [InlineData("settings")]
    [InlineData("rule")]
    [InlineData("campaign")]
    public async Task A_save_from_the_admin_waits_for_a_reading_under_way(string screen)
    {
        var connection = await fixture.NewMigratedDatabaseAsync();
        await using var db = new PeekboxDbContext(new DbContextOptionsBuilder<PeekboxDbContext>().UseNpgsql(connection).Options);
        var store = NewStore();
        var limits = fixture.Factory.Services.GetRequiredService<BuilderLimits>();
        var cancel = TestContext.Current.CancellationToken;
        var underWay = new TaskCompletionSource<int>();
        var held = store.RefreshAsync(_ => underWay.Task, _ => { }, cancel);

        Task save = screen switch
        {
            "settings" => new AdminSettings(db, store, TimeProvider.System).SaveAsync(
                new("0901 234 567", "shop@peekbox.vn", "1 Lê Lợi", "8–17h", "https://zalo.me/0901234567", "7"), cancel),
            "rule" => new AdminDeliveryRules(db, store, limits, TimeProvider.System).SaveRuleAsync(new("3", "17:00"), cancel),
            _ => new AdminCampaigns(db, store, limits, TimeProvider.System).SaveAsync(
                0, new("tet", "Tết", "", TestDates.TodayInVietnam.ToString("yyyy-MM-dd"), TestDates.TodayInVietnam.AddDays(9).ToString("yyyy-MM-dd"), "", ""), cancel),
        };
        await Task.WhenAny(save, Task.Delay(TimeSpan.FromSeconds(2), cancel));
        var finishedEarly = save.IsCompleted;

        underWay.SetResult(0);
        await Task.WhenAll(held, save);

        Assert.False(finishedEarly, $"the {screen} save did not wait");
    }
}
