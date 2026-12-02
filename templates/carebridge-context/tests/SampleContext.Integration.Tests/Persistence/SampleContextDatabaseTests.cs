using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Containers;
using Npgsql;

// One PostgreSQL 18 container for the whole assembly; every test creates its own empty database.
[assembly: AssemblyFixture(typeof(PostgresFixture))]

namespace SampleContext.Integration.Tests.Persistence;

/// <summary>
/// Sample integration test on a fresh PostgreSQL database. Replace the SQL with the context's EF Core migrations once
/// the data building block (#38) exists: apply them to the empty database, then assert on the schema.
/// </summary>
public sealed class SampleContextDatabaseTests(PostgresFixture postgres)
{
    [IntegrationFact]
    public async Task Schema_OnEmptyDatabase_StoresAndReadsAnExampleItem()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        var database = await postgres.CreateDatabaseAsync(nameof(SampleContextDatabaseTests), ct);
        await using var connection = await database.OpenConnectionAsync(ct);
        await using (var create = new NpgsqlCommand(
            "CREATE TABLE example_items (id uuid PRIMARY KEY, title text NOT NULL);"
            + "INSERT INTO example_items (id, title) VALUES (@id, 'Follow-up call');",
            connection))
        {
            create.Parameters.AddWithValue("id", id);
            await create.ExecuteNonQueryAsync(ct);
        }

        await using var read = new NpgsqlCommand("SELECT title FROM example_items WHERE id = @id", connection);
        read.Parameters.AddWithValue("id", id);
        var title = await read.ExecuteScalarAsync(ct);

        title.ShouldBe("Follow-up call");
    }
}
