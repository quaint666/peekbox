using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Peekbox.Web.Data;

namespace Peekbox.Tests;

// The BrandNames migration: a database made before the invented brands still holds "Thương hiệu A" to "H" (the seed only
// fills an empty table). The migration renames those, and only those.
[Collection(DatabaseCollection.Name)]
public class BrandNamesMigrationTests(PeekboxFixture fixture)
{
    private const string Before = "20261130223813_TwoStepCode";   // the last migration before BrandNames

    [Fact]
    public async Task A_placeholder_brand_is_renamed_and_a_brand_typed_by_an_admin_is_kept()
    {
        var connection = await fixture.NewEmptyDatabaseAsync();
        var options = new DbContextOptionsBuilder<PeekboxDbContext>().UseNpgsql(connection).Options;
        await using var context = new PeekboxDbContext(options);

        await context.GetService<IMigrator>().MigrateAsync(Before, TestContext.Current.CancellationToken);
        SeedData.Run(context);   // the items as the seed makes them today
        var slugs = await context.Products.OrderBy(p => p.Id).Select(p => p.Slug).Take(3).ToListAsync(cancellationToken: TestContext.Current.CancellationToken);
        await context.Database.ExecuteSqlRawAsync("UPDATE \"Products\" SET \"Brand\" = 'Thương hiệu C'", cancellationToken: TestContext.Current.CancellationToken);
        await context.Database.ExecuteSqlRawAsync("UPDATE \"Products\" SET \"Brand\" = 'Nhà cung cấp riêng' WHERE \"Slug\" = {0}", slugs[0]);

        await context.GetService<IMigrator>().MigrateAsync(cancellationToken: TestContext.Current.CancellationToken);

        var brands = await context.Products.AsNoTracking().ToDictionaryAsync(p => p.Slug, p => p.Brand, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("Nhà cung cấp riêng", brands[slugs[0]]);
        Assert.DoesNotContain(brands.Values, b => b.StartsWith("Thương hiệu "));
        Assert.Equal("Trà Hiên Xưa", brands["tra-sen"]);
        Assert.Equal(26, brands.Values.Distinct().Count());   // the 25 invented brands and the one typed by hand
    }

    [Fact]
    public async Task A_new_database_ends_with_the_invented_brands_and_none_of_the_old_ones()
    {
        var connection = await fixture.NewMigratedDatabaseAsync();
        var options = new DbContextOptionsBuilder<PeekboxDbContext>().UseNpgsql(connection).Options;
        await using var context = new PeekboxDbContext(options);

        var brands = await context.Products.AsNoTracking().Select(p => p.Brand).Distinct().ToListAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(25, brands.Count);
    }
}
