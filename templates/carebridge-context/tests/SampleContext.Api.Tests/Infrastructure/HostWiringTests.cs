using System.Diagnostics.Metrics;
using System.Net;
using CareBridge.BuildingBlocks.Testing.Categories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SampleContext.Api.Infrastructure.Persistence;
using SampleContext.Api.Infrastructure.Telemetry;

namespace SampleContext.Api.Tests.Infrastructure;

/// <summary>
/// The platform wiring of the host: ServiceDefaults' health endpoints, the DbContext with the CareBridge conventions and
/// migrations that match the model, and the context's meter.
/// </summary>
[Collection(SampleContextApiTestGroup.Name)]
public sealed class HostWiringTests(SampleContextApiFactory factory)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationTheory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task HealthEndpoint_WithDatabaseUp_ReturnsHealthy(string path)
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(path, CancellationToken);

        // /health/ready includes the DbContext check (AddCareBridgeDbContext) and the dead-letter check (messaging).
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(CancellationToken)).ShouldBe("Healthy");
    }

    [Fact]
    public void Migrations_MatchTheModel()
    {
        // A model change without a migration fails here, without Docker. Add one with
        // dotnet ef migrations add <Name> --project src/Contexts/SampleContext/SampleContext.Api --output-dir Infrastructure/Persistence/Migrations
        using var db = new SampleContextDesignTimeDbContextFactory().CreateDbContext([]);

        db.Database.HasPendingModelChanges().ShouldBeFalse();
    }

    [Fact]
    public void Model_MapsExampleItemsWithTheCareBridgeConventions()
    {
        using var db = new SampleContextDesignTimeDbContextFactory().CreateDbContext([]);

        var entity = db.Model.FindEntityType(typeof(Domain.ExampleItems.ExampleItem)).ShouldNotBeNull();
        entity.GetTableName().ShouldBe("example_items");
        entity.FindProperty(nameof(Domain.ExampleItems.ExampleItem.Status)).ShouldNotBeNull().GetColumnType().ShouldBe("text");
        entity.FindProperty("CreatedAt").ShouldNotBeNull();
        entity.FindProperty("RowVersion").ShouldNotBeNull().IsConcurrencyToken.ShouldBeTrue();
    }

    [Fact]
    public void Metrics_FollowTheMetricConventions()
    {
        // CreateCareBridgeMeter and CreateCareBridgeCounter throw for a name or unit that breaks the conventions.
        using var services = new ServiceCollection().AddMetrics().BuildServiceProvider();

        var metrics = new SampleContextMetrics(services.GetRequiredService<IMeterFactory>());

        metrics.ShouldNotBeNull();
    }
}
