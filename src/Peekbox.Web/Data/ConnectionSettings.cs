using System.Data.Common;
using Npgsql;

namespace Peekbox.Web.Data;

// What the app changes in the configured connection string before it uses it (the site and the migration bundle alike).
public static class ConnectionSettings
{
    // The most connections the app keeps open when the string names no size. The driver's own default (100) is also the server's
    // default for all connections, so requests piling up could take every one and leave none for the backup or the migration.
    public const int DefaultMaxPoolSize = 30;

    private static readonly string[] PoolSizeKeys = ["Maximum Pool Size", "MaxPoolSize"];

    // GSS (Kerberos) encryption is off whatever the string says: the driver tries it first by default, through the image's
    // libgssapi_krb5, and that has crashed Gom's process now and then (the same image and driver). Peekbox's server has no Kerberos.
    public static string For(string configured)
    {
        var given = new DbConnectionStringBuilder { ConnectionString = configured };
        var builder = new NpgsqlConnectionStringBuilder(configured) { GssEncryptionMode = GssEncryptionMode.Disable };
        if (!PoolSizeKeys.Any(given.ContainsKey))
        {
            builder.MaxPoolSize = DefaultMaxPoolSize;
        }

        return builder.ConnectionString;
    }
}
