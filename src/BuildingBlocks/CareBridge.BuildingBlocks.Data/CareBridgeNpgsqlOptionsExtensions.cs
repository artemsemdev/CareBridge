using Azure.Core;
using CareBridge.BuildingBlocks.Data.Entra;
using Microsoft.EntityFrameworkCore;
using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;

namespace CareBridge.BuildingBlocks.Data;

/// <summary>
/// The provider options every CareBridge <see cref="DbContext"/> uses, at run time and at design time:
/// Npgsql for PostgreSQL 18 and snake_case names for tables, columns, keys and indexes.
/// </summary>
public static class CareBridgeNpgsqlOptionsExtensions
{
    /// <summary>The PostgreSQL major version that CareBridge runs on (ADR-015).</summary>
    public const int PostgresMajorVersion = 18;

    /// <summary>
    /// Configures Npgsql with <paramref name="connectionString"/>, targets PostgreSQL 18 and applies the snake_case
    /// naming convention (<c>EFCore.NamingConventions</c>). Retries are not configured here: at run time the Aspire
    /// integration adds them (<see cref="CareBridgeDataExtensions.AddCareBridgeDbContext{TContext}"/>).
    /// </summary>
    /// <param name="optionsBuilder">The options builder of the context.</param>
    /// <param name="connectionString">The PostgreSQL connection string.</param>
    /// <param name="configureNpgsql">Optional extra Npgsql settings, for example a migrations history table.</param>
    /// <returns>The same options builder, for chaining.</returns>
    public static DbContextOptionsBuilder UseCareBridgeNpgsql(
        this DbContextOptionsBuilder optionsBuilder,
        string connectionString,
        Action<NpgsqlDbContextOptionsBuilder>? configureNpgsql = null) =>
        UseCareBridgeNpgsql(optionsBuilder, connectionString, credential: null, configureNpgsql);

    /// <summary>
    /// Configures Npgsql like <see cref="UseCareBridgeNpgsql(DbContextOptionsBuilder, string, Action{NpgsqlDbContextOptionsBuilder}?)"/>
    /// and signs in as <see cref="CareBridgeNpgsqlAuthentication"/> describes: with the connection string's password
    /// when it has one, otherwise with a Microsoft Entra token from <paramref name="credential"/> (#60).
    /// </summary>
    /// <param name="optionsBuilder">The options builder of the context.</param>
    /// <param name="connectionString">The PostgreSQL connection string.</param>
    /// <param name="credential">
    /// Returns the host's credential; called only when the connection string has no password. <see langword="null"/>
    /// leaves a connection string without a password as it is.
    /// </param>
    /// <param name="configureNpgsql">Optional extra Npgsql settings, for example a migrations history table.</param>
    /// <returns>The same options builder, for chaining.</returns>
    public static DbContextOptionsBuilder UseCareBridgeNpgsql(
        this DbContextOptionsBuilder optionsBuilder,
        string connectionString,
        Func<TokenCredential>? credential,
        Action<NpgsqlDbContextOptionsBuilder>? configureNpgsql = null)
    {
        ArgumentNullException.ThrowIfNull(optionsBuilder);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        return optionsBuilder
            .UseNpgsql(connectionString, npgsql =>
            {
                npgsql.SetPostgresVersion(PostgresMajorVersion, 0);
                if (credential is not null && CareBridgeNpgsqlAuthentication.UsesEntraAuthentication(connectionString))
                {
                    npgsql.ConfigureDataSource(dataSource => dataSource.UseCareBridgeAuthentication(credential));
                }

                configureNpgsql?.Invoke(npgsql);
            })
            .UseSnakeCaseNamingConvention();
    }
}
