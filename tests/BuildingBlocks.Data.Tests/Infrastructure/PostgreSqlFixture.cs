using Npgsql;
using Testcontainers.PostgreSql;

namespace BuildingBlocks.Data.Tests.Infrastructure;

/// <summary>
/// One throwaway PostgreSQL 18 container for the tests in <see cref="PostgreSqlCollectionDefinition"/>. Each test creates its
/// own empty database with <see cref="CreateDatabaseAsync"/>, so tests never see each other's rows.
/// </summary>
/// <remarks>
/// Uses Testcontainers directly. The shared PostgreSQL fixture of the testing building block (#43) can replace it
/// once it lands.
/// </remarks>
public sealed class PostgreSqlFixture : IAsyncLifetime
{
    /// <summary>The image: PostgreSQL 18, as in the AppHost and Azure (ADR-015).</summary>
    public const string Image = "postgres:18";

    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder(Image).Build();

    /// <summary>Creates an empty database with a unique name and returns its connection string.</summary>
    /// <returns>The connection string of the new database.</returns>
    public async Task<string> CreateDatabaseAsync()
    {
        var name = $"test_{Guid.NewGuid():N}";

        await using (var connection = new NpgsqlConnection(_container.GetConnectionString()))
        {
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand($"CREATE DATABASE \"{name}\"", connection);
            await command.ExecuteNonQueryAsync();
        }

        return new NpgsqlConnectionStringBuilder(_container.GetConnectionString()) { Database = name }.ConnectionString;
    }

    /// <inheritdoc />
    public async ValueTask InitializeAsync() => await _container.StartAsync();

    /// <inheritdoc />
    public async ValueTask DisposeAsync() => await _container.DisposeAsync();
}

/// <summary>The tests that share one <see cref="PostgreSqlFixture"/> container.</summary>
[CollectionDefinition(Name)]
public sealed class PostgreSqlCollectionDefinition : ICollectionFixture<PostgreSqlFixture>
{
    /// <summary>The collection name.</summary>
    public const string Name = "PostgreSQL";
}
