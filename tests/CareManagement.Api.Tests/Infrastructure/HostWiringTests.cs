using System.Diagnostics.Metrics;
using System.Net;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareManagement.Api.Features.ListCases;
using CareManagement.Api.Infrastructure.Persistence;
using CareManagement.Api.Infrastructure.Telemetry;
using CareManagement.Domain.CarePlans;
using CareManagement.Domain.Cases;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Case = CareManagement.Domain.Cases.Case;

namespace CareManagement.Api.Tests.Infrastructure;

/// <summary>
/// The platform wiring of the host: ServiceDefaults' health endpoints, the DbContext with the CareBridge conventions and
/// migrations that match the model, and the context's meter.
/// </summary>
[Collection(CareManagementApiTestGroup.Name)]
public sealed class HostWiringTests(CareManagementApiFactory factory)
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
        // dotnet ef migrations add <Name> --project src/Contexts/CareManagement/CareManagement.Api --output-dir Infrastructure/Persistence/Migrations
        using var db = new CareManagementDesignTimeDbContextFactory().CreateDbContext([]);

        db.Database.HasPendingModelChanges().ShouldBeFalse();
    }

    [Theory]
    [InlineData(typeof(Case), "cases")]
    [InlineData(typeof(CarePlan), "care_plans")]
    [InlineData(typeof(Milestone), "milestones")]
    public void Model_MapsTheAggregatesWithTheCareBridgeConventions(Type type, string table)
    {
        using var db = new CareManagementDesignTimeDbContextFactory().CreateDbContext([]);

        var entity = db.Model.FindEntityType(type).ShouldNotBeNull();
        entity.GetTableName().ShouldBe(table);
        entity.FindProperty("Status").ShouldNotBeNull().GetColumnType().ShouldBe("text", "enums are stored as strings");
        entity.FindProperty("CreatedAt").ShouldNotBeNull();
        entity.FindProperty("RowVersion").ShouldNotBeNull().IsConcurrencyToken.ShouldBeTrue();
    }

    [Fact]
    public void Model_IndexesTheListFiltersAndTheCursorOrder()
    {
        using var db = new CareManagementDesignTimeDbContextFactory().CreateDbContext([]);

        var indexes = db.Model.FindEntityType(typeof(Case)).ShouldNotBeNull().GetIndexes()
            .Select(index => index.GetDatabaseName())
            .ToList();

        indexes.ShouldBe(
            [
                "ix_cases_discharge_date_id",
                "ix_cases_opened_at_id",
                "ix_cases_patient_ref",
                "ix_cases_status_discharge_date_id",
                "ix_cases_status_rank_id",
            ],
            ignoreOrder: true);
    }

    [Fact]
    public void Model_ComputesTheStatusRankOfTheListInLifecycleOrder()
    {
        using var db = new CareManagementDesignTimeDbContextFactory().CreateDbContext([]);

        var rank = db.Model.FindEntityType(typeof(Case)).ShouldNotBeNull().FindProperty(CaseConfiguration.StatusRankProperty).ShouldNotBeNull();

        rank.GetColumnName().ShouldBe("status_rank");
        rank.GetIsStored().ShouldBe(true);
        rank.GetComputedColumnSql().ShouldBe(
            "CASE status WHEN 'Open' THEN 0 WHEN 'Active' THEN 1 WHEN 'OnHold' THEN 2 WHEN 'Readmitted' THEN 3 WHEN 'Closed' THEN 4 END");
        CaseListSort.StatusOrder.ShouldBe(Enum.GetValues<CaseStatus>(), ignoreOrder: true, "every status has exactly one rank");
    }

    [Fact]
    public void Model_IndexesTheOpenMilestonesByDueDateForTheScheduler()
    {
        using var db = new CareManagementDesignTimeDbContextFactory().CreateDbContext([]);

        var index = db.Model.FindEntityType(typeof(Milestone)).ShouldNotBeNull().GetIndexes()
            .Single(candidate => candidate.GetDatabaseName() == "ix_milestones_open_due_date");

        index.Properties.Select(property => ((IReadOnlyProperty)property).GetColumnName()).ShouldBe(["due_date"]);
        index.GetFilter().ShouldBe("status IN ('Pending', 'Due')");
    }

    [Fact]
    public void Metrics_FollowTheMetricConventions()
    {
        // CreateCareBridgeMeter and CreateCareBridgeCounter throw for a name or unit that breaks the conventions.
        using var services = new ServiceCollection().AddMetrics().BuildServiceProvider();

        var metrics = new CareManagementMetrics(services.GetRequiredService<IMeterFactory>());

        metrics.ShouldNotBeNull();
    }
}
