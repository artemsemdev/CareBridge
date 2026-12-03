using System.Diagnostics.Metrics;
using System.Net;
using CareBridge.BuildingBlocks.Testing.Categories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Monitoring.Api.Infrastructure.Persistence;
using Monitoring.Api.Infrastructure.Telemetry;
using Monitoring.Domain.Observations;

namespace Monitoring.Api.Tests.Infrastructure;

/// <summary>
/// The platform wiring of the host: ServiceDefaults' health endpoints, the DbContext with the CareBridge conventions and
/// migrations that match the model, and the context's meter.
/// </summary>
[Collection(MonitoringApiTestGroup.Name)]
public sealed class HostWiringTests(MonitoringApiFactory factory)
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
        // dotnet ef migrations add <Name> --project src/Contexts/Monitoring/Monitoring.Api --output-dir Infrastructure/Persistence/Migrations
        using var db = new MonitoringDesignTimeDbContextFactory().CreateDbContext([]);

        db.Database.HasPendingModelChanges().ShouldBeFalse();
    }

    [Fact]
    public void Model_MapsObservationsWithTheCareBridgeConventions()
    {
        using var db = new MonitoringDesignTimeDbContextFactory().CreateDbContext([]);

        var entity = db.Model.FindEntityType(typeof(Observation)).ShouldNotBeNull();
        entity.GetTableName().ShouldBe("observations");
        entity.FindProperty(nameof(Observation.Type)).ShouldNotBeNull().GetColumnName().ShouldBe("code");
        entity.FindProperty(nameof(Observation.Value)).ShouldNotBeNull().GetColumnType().ShouldBe("numeric(6,2)");
        entity.FindProperty(nameof(Observation.Source)).ShouldNotBeNull().GetColumnType().ShouldBe("text");
        entity.FindProperty("CreatedAt").ShouldNotBeNull();
        entity.FindProperty("RowVersion").ShouldNotBeNull().IsConcurrencyToken.ShouldBeTrue();
        entity.GetIndexes().Select(index => index.GetDatabaseName()).ShouldBe(
            ["ix_observations_case_id_code_effective_at_id", "ix_observations_case_id_effective_at_id"],
            ignoreOrder: true);
    }

    [Fact]
    public void Model_StoresEveryObservationTypeAsItsLoincCode()
    {
        foreach (var type in ObservationType.All)
        {
            var code = (string)ObservationConfiguration.TypeConverter.ConvertToProvider(type)!;

            code.ShouldBe(type.Code);
            code.Length.ShouldBeLessThanOrEqualTo(ObservationConfiguration.CodeMaxLength);
            type.Unit.Length.ShouldBeLessThanOrEqualTo(ObservationConfiguration.UnitMaxLength);
            ObservationConfiguration.TypeConverter.ConvertFromProvider(code).ShouldBeSameAs(type);
        }
    }

    [Fact]
    public void Model_StoredCodeNotInTheCatalog_Throws()
    {
        // A row changed outside the application fails loudly instead of being read as some other type.
        Should.Throw<InvalidOperationException>(() => ObservationConfiguration.TypeConverter.ConvertFromProvider("0000-0"));
    }

    [Fact]
    public void Metrics_FollowTheMetricConventions()
    {
        // CreateCareBridgeMeter and CreateCareBridgeCounter throw for a name or unit that breaks the conventions.
        using var services = new ServiceCollection().AddMetrics().BuildServiceProvider();

        var metrics = new MonitoringMetrics(services.GetRequiredService<IMeterFactory>());

        metrics.ShouldNotBeNull();
    }
}
