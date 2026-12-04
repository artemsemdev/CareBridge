using System.Globalization;
using System.Security.Cryptography;
using Audit.Api.Infrastructure.Persistence;
using Audit.Migrator;
using CareBridge.BuildingBlocks.Data;
using CareBridge.BuildingBlocks.Data.Migrations;
using CareBridge.BuildingBlocks.Testing.Containers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace Audit.Api.Tests.Infrastructure;

/// <summary>
/// An audit database as the AppHost runs it: migrated by the real migrator as the owner (the container's superuser),
/// with a runtime login of its own that is only a member of <see cref="AppendOnlyAccess.WriterRole"/>. The API connects
/// with <see cref="RuntimeConnectionString"/>; a test that plays the database owner (or an attacker with the owner's
/// rights) uses <see cref="Owner"/>.
/// </summary>
/// <remarks>
/// Roles are cluster-wide and the tests share one server, so every database gets its own login name. The password is
/// generated per database and never leaves the test process (CLAUDE.md: no committed credentials).
/// </remarks>
/// <param name="Owner">The database, with the owner's connection string.</param>
/// <param name="RuntimeLogin">The API's login.</param>
/// <param name="RuntimeConnectionString">The API's connection string: the same database as the runtime login.</param>
public sealed record AuditDatabase(PostgresDatabase Owner, string RuntimeLogin, string RuntimeConnectionString)
{
    /// <summary>Creates a database on the server, migrates it and creates its runtime login.</summary>
    /// <param name="postgres">The server.</param>
    /// <param name="prefix">The database name prefix.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The database.</returns>
    public static async Task<AuditDatabase> CreateAsync(PostgresFixture postgres, string prefix, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(postgres);

        return await CreateAsync(await postgres.CreateDatabaseAsync(prefix, cancellationToken), cancellationToken);
    }

    /// <summary>Migrates an empty database and creates its runtime login.</summary>
    /// <param name="owner">The database, with the owner's connection string.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The database.</returns>
    public static async Task<AuditDatabase> CreateAsync(PostgresDatabase owner, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var login = "audit_api_" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6));
        var password = GeneratedSecret.Create("Pg");

        var exitCode = await MigrateAsync(owner.ConnectionString, login, password, cancellationToken);
        if (exitCode != 0)
        {
            throw new InvalidOperationException($"The audit migrator exited with {exitCode.ToString(CultureInfo.InvariantCulture)}.");
        }

        var runtime = new NpgsqlConnectionStringBuilder(owner.ConnectionString) { Username = login, Password = password };
        return new AuditDatabase(owner, login, runtime.ConnectionString);
    }

    /// <summary>Runs the real migration worker (Audit.Migrator) against a database.</summary>
    /// <param name="connectionString">The owner's connection string.</param>
    /// <param name="runtimeLogin">The runtime login to create, or <see langword="null"/> for none.</param>
    /// <param name="runtimePassword">Its password.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The migrator's exit code: 0 on success.</returns>
    public static async Task<int> MigrateAsync(string connectionString, string? runtimeLogin, string? runtimePassword, CancellationToken cancellationToken)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            DisableDefaults = true,
            EnvironmentName = Environments.Development,
        });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"ConnectionStrings:{AuditDbContext.ConnectionName}"] = connectionString,
            [$"{AppendOnlyAccess.SectionName}:RuntimeLogin"] = runtimeLogin,
            [$"{AppendOnlyAccess.SectionName}:RuntimePassword"] = runtimePassword,
        });
        builder.AddAuditMigrator();

        using var host = builder.Build();
        return await host.RunMigrationWorkerAsync(cancellationToken);
    }

    /// <summary>Opens a context as the runtime login, with the API's provider options (PostgreSQL 18, snake_case).</summary>
    /// <returns>The context.</returns>
    public AuditDbContext OpenRuntimeContext() => Open(RuntimeConnectionString);

    /// <summary>Opens a context as the owner.</summary>
    /// <returns>The context.</returns>
    public AuditDbContext OpenOwnerContext() => Open(Owner.ConnectionString);

    /// <summary>Opens a context on a connection string with the API's provider options.</summary>
    /// <param name="connectionString">The connection string.</param>
    /// <returns>The context.</returns>
    public static AuditDbContext Open(string connectionString)
    {
        var options = new DbContextOptionsBuilder<AuditDbContext>();
        options.UseCareBridgeNpgsql(connectionString);
        return new AuditDbContext(options.Options);
    }

    /// <summary>Opens a connection as the runtime login.</summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The open connection.</returns>
    public async Task<NpgsqlConnection> OpenRuntimeConnectionAsync(CancellationToken cancellationToken)
    {
        var connection = new NpgsqlConnection(RuntimeConnectionString);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }

    /// <summary>Runs a command as the owner.</summary>
    /// <param name="sql">The command.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The number of rows it affected.</returns>
    public async Task<int> ExecuteAsOwnerAsync(string sql, CancellationToken cancellationToken)
    {
        await using var connection = await Owner.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>Runs a scalar query as the owner.</summary>
    /// <param name="sql">The query.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The value as a number.</returns>
    public async Task<long> ScalarAsOwnerAsync(string sql, CancellationToken cancellationToken)
    {
        await using var connection = await Owner.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
    }

    /// <inheritdoc />
    public override string ToString() => Owner.Name; // never print a connection string
}
