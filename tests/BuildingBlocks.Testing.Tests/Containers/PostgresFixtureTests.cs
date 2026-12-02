using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Containers;
using Npgsql;

namespace BuildingBlocks.Testing.Tests.Containers;

public sealed class PostgresFixtureTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [IntegrationFact]
    public async Task CreateDatabaseAsync_NewDatabase_RunsPostgreSql18()
    {
        var ct = TestContext.Current.CancellationToken;
        var database = await postgres.CreateDatabaseAsync(nameof(PostgresFixtureTests), ct);
        await using var connection = await database.OpenConnectionAsync(ct);

        var version = await ScalarAsync<string>(connection, "SHOW server_version", ct);

        version.ShouldStartWith("18.");
    }

    [IntegrationFact]
    public async Task CreateDatabaseAsync_TwoDatabases_DoNotShareTables()
    {
        var ct = TestContext.Current.CancellationToken;
        var first = await postgres.CreateDatabaseAsync("isolation", ct);
        var second = await postgres.CreateDatabaseAsync("isolation", ct);
        await using (var connection = await first.OpenConnectionAsync(ct))
        {
            await ExecuteAsync(connection, "CREATE TABLE probe (id int PRIMARY KEY); INSERT INTO probe VALUES (1);", ct);
        }

        await using var other = await second.OpenConnectionAsync(ct);
        var tables = await ScalarAsync<long>(
            other, "SELECT count(*) FROM information_schema.tables WHERE table_name = 'probe'", ct);

        tables.ShouldBe(0);
    }

    [IntegrationFact]
    public async Task CreateDatabaseAsync_WithPrefix_CreatesUniqueLowerCaseName()
    {
        var ct = TestContext.Current.CancellationToken;

        var first = await postgres.CreateDatabaseAsync("Orders.Tests", ct);
        var second = await postgres.CreateDatabaseAsync("Orders.Tests", ct);

        first.ShouldSatisfyAllConditions(
            () => first.Name.ShouldMatch("^orderstests_[0-9a-f]{8}$"),
            () => second.Name.ShouldNotBe(first.Name),
            () => first.ToString().ShouldBe(first.Name));
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(ct);
    }

    private static async Task<T> ScalarAsync<T>(NpgsqlConnection connection, string sql, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return (T)(await command.ExecuteScalarAsync(ct))!;
    }
}
