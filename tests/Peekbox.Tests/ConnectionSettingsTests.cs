using Microsoft.EntityFrameworkCore;
using Npgsql;
using Peekbox.Web.Data;

namespace Peekbox.Tests;

// What the app changes in the configured connection string before it uses it (Data/ConnectionSettings.cs).
[Collection(DatabaseCollection.Name)]
public class ConnectionSettingsTests(PeekboxFixture fixture)
{
    private const string Plain = "Host=db;Port=5432;Username=quaint;Password=not-a-secret;Database=peekbox";

    private static NpgsqlConnectionStringBuilder Parsed(string configured) => new(ConnectionSettings.For(configured));

    [Theory]
    [InlineData(Plain)]
    [InlineData(Plain + ";Gss Encryption Mode=Prefer")]
    public void Gss_encryption_is_off_whatever_the_setting_says(string configured) =>
        Assert.Equal(GssEncryptionMode.Disable, Parsed(configured).GssEncryptionMode);

    [Fact]
    public void The_pool_is_capped_when_the_setting_names_no_size()
    {
        var used = Parsed(Plain);

        Assert.Equal(30, used.MaxPoolSize);
        Assert.Equal(("db", "quaint", "not-a-secret", "peekbox"), (used.Host, used.Username, used.Password, used.Database));
    }

    [Theory]
    [InlineData("Maximum Pool Size=7")]
    [InlineData("maxpoolsize=7")]
    public void A_pool_size_the_setting_names_is_kept(string size) => Assert.Equal(7, Parsed(Plain + ";" + size).MaxPoolSize);

    [Fact]
    public async Task The_running_app_uses_the_changed_string()
    {
        var used = await fixture.WithDbAsync(db => Task.FromResult(new NpgsqlConnectionStringBuilder(db.Database.GetConnectionString())));

        Assert.Equal((GssEncryptionMode.Disable, 30), (used.GssEncryptionMode, used.MaxPoolSize));
    }
}
