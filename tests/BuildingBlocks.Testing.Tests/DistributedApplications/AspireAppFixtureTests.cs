using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.DistributedApplications;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace BuildingBlocks.Testing.Tests.DistributedApplications;

/// <summary>The sample AppHost (one PostgreSQL database), started once for the tests in this class.</summary>
public sealed class SampleAppFixture : AspireAppFixture<Projects.BuildingBlocks_Testing_SampleAppHost>
{
    public const string Database = "probe-db";

    protected override IEnumerable<string> ResourcesToWaitFor => [Database];
}

public sealed class AspireAppFixtureTests(SampleAppFixture app) : IClassFixture<SampleAppFixture>
{
    [IntegrationFact]
    public async Task InitializeAsync_SampleAppHost_StartsDatabaseThatAcceptsQueries()
    {
        var ct = TestContext.Current.CancellationToken;
        var connectionString = await app.GetConnectionStringAsync(SampleAppFixture.Database, ct);
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand("SELECT current_database()", connection);

        var database = await command.ExecuteScalarAsync(ct);

        database.ShouldBe(SampleAppFixture.Database);
    }

    [IntegrationFact]
    public void App_AfterInitialize_ExposesTheAppHostResources()
    {
        var resources = app.App.Services
            .GetRequiredService<Aspire.Hosting.ApplicationModel.DistributedApplicationModel>()
            .Resources.Select(resource => resource.Name)
            .ToList();

        resources.ShouldSatisfyAllConditions(
            () => resources.ShouldContain("probe-postgres"),
            () => resources.ShouldContain(SampleAppFixture.Database));
    }
}
