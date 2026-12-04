using System.Data.Common;
using System.Globalization;
using Microsoft.Extensions.Configuration;

namespace CareBridge.Bff.Persistence;

/// <summary>
/// Caps the BFF's Npgsql connection pool at <see cref="DefaultMaxPoolSize"/>, unless the connection string sets its own
/// maximum. Npgsql's default, 100, is the whole of a PostgreSQL server's default <c>max_connections</c>, and the BFF
/// shares its server with the contexts: a burst of session reads could take every connection and fail the contexts'
/// requests with <c>53300: too many clients</c>. With the cap, a burst waits for a pooled connection instead.
/// </summary>
internal static class BffConnectionPool
{
    /// <summary>The largest pool the BFF opens: a session read or renewal holds a connection for milliseconds.</summary>
    public const int DefaultMaxPoolSize = 30;

    /// <summary>The connection string keywords that Npgsql reads as the maximum pool size.</summary>
    private static readonly string[] MaxPoolSizeKeywords = ["Maximum Pool Size", "Max Pool Size", "MaxPoolSize"];

    /// <summary>
    /// Adds <c>Maximum Pool Size=30</c> to <c>ConnectionStrings:{connectionName}</c> (or its portable alias, with
    /// <c>_</c> for <c>-</c>) when the connection string has no maximum of its own. A missing connection string is left
    /// missing: the DbContext registration reports it.
    /// </summary>
    /// <param name="configuration">The host configuration.</param>
    /// <param name="connectionName">The connection name, <see cref="BffDbContext.ConnectionName"/>.</param>
    public static void Cap(IConfiguration configuration, string connectionName)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionName);

        foreach (var name in new[] { connectionName, connectionName.Replace('-', '_') }.Distinct(StringComparer.Ordinal))
        {
            var key = $"ConnectionStrings:{name}";
            var connectionString = configuration[key];
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                continue;
            }

            var keywords = new DbConnectionStringBuilder { ConnectionString = connectionString };
            if (MaxPoolSizeKeywords.Any(keywords.ContainsKey))
            {
                return;
            }

            configuration[key] = string.Create(
                CultureInfo.InvariantCulture,
                $"{connectionString.TrimEnd(';')};Maximum Pool Size={DefaultMaxPoolSize}");
            return;
        }
    }
}
