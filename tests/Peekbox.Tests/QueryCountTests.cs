using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Peekbox.Web.Data;
using Peekbox.Web.Services;
using System.Data.Common;

namespace Peekbox.Tests;

// How many database commands a page sends (wave 6). A page that loops over its items and asks the database once for each looks fine with
// three items and is slow with thirty; nothing else in the suite would notice. Each page has a ceiling a little above what it sends today,
// and the pages that list a box must send the same number for a box of 2 items and for one of 12.
[Collection(DatabaseCollection.Name)]
public class QueryCountTests(PeekboxFixture fixture, ITestOutputHelper output)
{
    // Counts every command EF sends, from one place: reset, make one request, read.
    private sealed class CommandCounter : DbCommandInterceptor
    {
        private int _count;

        public int Count => _count;

        public void Reset() => Interlocked.Exchange(ref _count, 0);

        public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result) { Interlocked.Increment(ref _count); return result; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default) { Interlocked.Increment(ref _count); return new(result); }

        public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result) { Interlocked.Increment(ref _count); return result; }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) { Interlocked.Increment(ref _count); return new(result); }

        public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result) { Interlocked.Increment(ref _count); return result; }

        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default) { Interlocked.Increment(ref _count); return new(result); }
    }

    private (WebApplicationFactory<Program> Factory, CommandCounter Counter) Counting()
    {
        var counter = new CommandCounter();
        var factory = fixture.Factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.ConfigureDbContext<PeekboxDbContext>(options => options.AddInterceptors(counter))));
        return (factory, counter);
    }

    // A box of the first n items of the catalogue (different categories, each once), as a visitor's cookie would name it.
    private async Task<string> BoxAsync(int items)
    {
        var token = Guid.NewGuid().ToString("N");
        // In date only: the cart writes a count for each item that is not, which this test would read as a query per item.
        var lastDayTooSoon = TestDates.Delivery.AddDays(BuilderLimits.ShelfMarginDays);
        await fixture.WithDbAsync(async db =>
        {
            var hamper = new Hamper
            {
                Token = token, BudgetVnd = 5_000_000, DeliveryDate = TestDates.Delivery, PackagingId = "hard-bow",
                CreatedAt = TestClock.Instance.GetUtcNow(), UpdatedAt = TestClock.Instance.GetUtcNow(),
            };
            foreach (var id in await db.Products.AsNoTracking().Where(p => p.Stock > 0 && (p.ExpiryDate == null || p.ExpiryDate > lastDayTooSoon)).OrderBy(p => p.CategoryId).ThenBy(p => p.Id).Select(p => p.Id).Take(items).ToListAsync())
            {
                hamper.Items.Add(new HamperItem { ProductId = id, Quantity = 1 });
            }

            db.Hampers.Add(hamper);
            return await db.SaveChangesAsync();
        });
        return token;
    }

    private async Task<int> CountAsync(WebApplicationFactory<Program> factory, CommandCounter counter, string path, string? box)
    {
        var visitor = new Visitor(fixture.Client(factory), box);
        await visitor.PageAsync(path);   // the first request warms what the app caches (and is not counted)
        counter.Reset();
        await visitor.PageAsync(path);
        var count = counter.Count;
        output.WriteLine($"{path}{(box is null ? "" : " (with a box)")}: {count} commands");
        return count;
    }

    [Theory]
    [InlineData("/", false, 5)]
    [InlineData("/builder", true, 20)]
    [InlineData("/builder/review", true, 6)]
    [InlineData("/items/tra-sen", true, 10)]
    [InlineData("/cart", true, 8)]
    [InlineData("/dip/tet", false, 6)]
    [InlineData("/blog", false, 2)]
    public async Task A_page_sends_no_more_commands_than_its_ceiling(string path, bool withBox, int ceiling)
    {
        var (factory, counter) = Counting();
        await using var _ = factory;

        var count = await CountAsync(factory, counter, path, withBox ? await BoxAsync(6) : null);

        Assert.True(count <= ceiling, $"{path} sent {count} commands; the ceiling is {ceiling}. A query inside a loop is the usual cause.");
    }

    [Theory]
    [InlineData("/builder")]
    [InlineData("/builder/review")]
    [InlineData("/cart")]
    [InlineData("/items/tra-sen")]
    public async Task A_page_that_lists_the_box_sends_as_many_commands_for_twelve_items_as_for_two(string path)
    {
        var (factory, counter) = Counting();
        await using var _ = factory;

        var small = await CountAsync(factory, counter, path, await BoxAsync(2));
        var large = await CountAsync(factory, counter, path, await BoxAsync(12));

        Assert.True(large == small, $"{path}: {small} commands with 2 items, {large} with 12. The number grows with the box.");
    }

    [Fact]
    public async Task The_order_page_sends_no_more_commands_than_its_ceiling()
    {
        var (token, _, stock) = await TestOrders.PlaceAsync(fixture, 1, PaymentMethod.CashOnDelivery);
        try
        {
            var (factory, counter) = Counting();
            await using var _ = factory;

            var count = await CountAsync(factory, counter, $"/orders/{token}", null);

            Assert.True(count <= 5, $"the order page sent {count} commands");
        }
        finally
        {
            await TestOrders.RestoreStockAsync(fixture, stock);
        }
    }
}
