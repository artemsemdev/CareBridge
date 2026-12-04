using System.Diagnostics.Metrics;
using System.Net;
using CareBridge.BuildingBlocks.Messaging;
using CareBridge.BuildingBlocks.Testing.Categories;
using Insights.Api.Infrastructure.Persistence;
using Insights.Api.Infrastructure.Projections;
using Insights.Api.Infrastructure.Telemetry;
using Insights.Domain.Projections;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Insights.Api.Tests.Infrastructure;

/// <summary>
/// The platform wiring of the host: ServiceDefaults' health endpoints, the DbContext with the CareBridge conventions and
/// migrations that match the model, and the context's meter.
/// </summary>
[Collection(InsightsApiTestGroup.Name)]
public sealed class HostWiringTests(InsightsApiFactory factory)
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
        // dotnet ef migrations add <Name> --project src/Contexts/Insights/Insights.Api --output-dir Infrastructure/Persistence/Migrations
        using var db = new InsightsDesignTimeDbContextFactory().CreateDbContext([]);

        db.Database.HasPendingModelChanges().ShouldBeFalse();
    }

    [Fact]
    public void Model_MapsTheProjectionsWithTheCareBridgeConventions_AndTheArchiveWithout()
    {
        using var db = new InsightsDesignTimeDbContextFactory().CreateDbContext([]);

        var task = db.Model.FindEntityType(typeof(TaskState)).ShouldNotBeNull();
        task.GetTableName().ShouldBe("task_state");
        task.FindProperty(nameof(TaskState.Status)).ShouldNotBeNull().GetColumnType().ShouldBe("character varying(16)");
        task.FindProperty("CreatedAt").ShouldNotBeNull();
        task.FindProperty("RowVersion").ShouldNotBeNull().IsConcurrencyToken.ShouldBeTrue();

        var archive = db.Model.FindEntityType(typeof(ArchivedEventRecord)).ShouldNotBeNull();
        archive.GetTableName().ShouldBe("event_archive");
        archive.FindProperty(nameof(ArchivedEventRecord.Payload)).ShouldNotBeNull().GetColumnType().ShouldBe("jsonb");
        archive.FindProperty("CreatedAt").ShouldBeNull("the archive is append-only: no audit columns");
        archive.FindProperty("RowVersion").ShouldBeNull();
    }

    [Fact]
    public void ShadowTables_AreTheLiveTablesTwins_InTheRebuildSchema()
    {
        // The swap moves the shadow tables into public: they must have the live tables' columns, keys and indexes.
        using var live = new InsightsDesignTimeDbContextFactory().CreateDbContext([]);
        using var connection = new NpgsqlConnection("Host=localhost;Database=design");
        using var shadow = ShadowProjectionDbContext.Create(connection, TimeProvider.System);

        var shadowTables = shadow.GetService<IDesignTimeModel>().Model.GetRelationalModel().Tables.ToList();
        shadowTables.Select(table => table.Name).Order(StringComparer.Ordinal).ShouldBe(ProjectionModel.Tables.Order(StringComparer.Ordinal));
        shadowTables.ShouldAllBe(table => table.Schema == ShadowProjectionDbContext.Schema);
        foreach (var shadowTable in shadowTables)
        {
            var liveTable = live.GetService<IDesignTimeModel>().Model.GetRelationalModel().FindTable(shadowTable.Name, null).ShouldNotBeNull();
            Describe(shadowTable).ShouldBe(Describe(liveTable), shadowTable.Name);
        }
    }

    [IntegrationFact]
    public void Messaging_SubscribesToEveryConsumedEvent_AndPublishesNothing()
    {
        using var client = factory.CreateClient();

        var registration = factory.Services.GetRequiredService<CareBridgeMessagingRegistration>();

        registration.Published.ShouldBeEmpty();
        registration.Subscribed.ShouldBe(ConsumedEvents.Types, ignoreOrder: true);
        registration.Subscriptions.Select(subscription => subscription.Subscription).Distinct().ShouldBe(["insights"]);
    }

    [Fact]
    public void Metrics_FollowTheMetricConventions()
    {
        // CreateCareBridgeMeter and CreateCareBridgeCounter throw for a name or unit that breaks the conventions.
        using var services = new ServiceCollection().AddMetrics().BuildServiceProvider();

        var metrics = new InsightsMetrics(services.GetRequiredService<IMeterFactory>());

        metrics.ShouldNotBeNull();
    }

    private static string[] Describe(ITable table) =>
    [
        .. table.Columns.Select(column => $"column {column.Name} {column.StoreType} {(column.IsNullable ? "null" : "not null")}"),
        $"key {table.PrimaryKey!.Name} ({string.Join(", ", table.PrimaryKey.Columns.Select(column => column.Name))})",
        .. table.Indexes.Select(index => $"index {index.Name} ({string.Join(", ", index.Columns.Select(column => column.Name))}) {index.Filter} {(index.IsDescending is { } descending ? string.Join(",", descending) : string.Empty)}"),
    ];
}
