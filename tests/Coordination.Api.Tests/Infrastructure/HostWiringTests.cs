using System.Diagnostics.Metrics;
using System.Net;
using CareBridge.BuildingBlocks.Testing.Categories;
using Coordination.Api.Infrastructure.Persistence;
using Coordination.Api.Infrastructure.Telemetry;
using Coordination.Domain.Appointments;
using Coordination.Domain.CareTasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Coordination.Api.Tests.Infrastructure;

/// <summary>
/// The platform wiring of the host: ServiceDefaults' health endpoints, the DbContext with the CareBridge conventions,
/// migrations that match the model, the task and appointment indexes, and the context's meter.
/// </summary>
[Collection(CoordinationApiTestGroup.Name)]
public sealed class HostWiringTests(CoordinationApiFactory factory)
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
        // dotnet ef migrations add <Name> --project src/Contexts/Coordination/Coordination.Api --output-dir Infrastructure/Persistence/Migrations
        using var db = new CoordinationDesignTimeDbContextFactory().CreateDbContext([]);

        db.Database.HasPendingModelChanges().ShouldBeFalse();
    }

    [Fact]
    public void Model_MapsTasksWithTheCareBridgeConventions()
    {
        using var db = new CoordinationDesignTimeDbContextFactory().CreateDbContext([]);

        var entity = db.Model.FindEntityType(typeof(CareTask)).ShouldNotBeNull();
        entity.GetTableName().ShouldBe("care_tasks");
        entity.FindProperty(nameof(CareTask.Status)).ShouldNotBeNull().GetColumnType().ShouldBe("character varying(16)");
        entity.FindProperty(nameof(CareTask.Priority)).ShouldNotBeNull().GetProviderClrType().ShouldBe(typeof(string));
        entity.FindProperty("CreatedAt").ShouldNotBeNull();
        entity.FindProperty("RowVersion").ShouldNotBeNull().IsConcurrencyToken.ShouldBeTrue();
        entity.GetIndexes().Select(index => index.GetDatabaseName()).ShouldBe(
            ["ux_care_tasks_alert_id", "ix_care_tasks_queue", "ix_care_tasks_assignee_id_status", "ix_care_tasks_case_id", "ix_care_tasks_status_due_at"],
            ignoreOrder: true);
        var alertIndex = entity.GetIndexes().Single(index => index.GetDatabaseName() == "ux_care_tasks_alert_id");
        alertIndex.IsUnique.ShouldBeTrue("one task per alert");
        alertIndex.GetFilter().ShouldBe("alert_id IS NOT NULL");
    }

    [Fact]
    public void Model_MapsAppointmentsWithTheCareBridgeConventions()
    {
        using var db = new CoordinationDesignTimeDbContextFactory().CreateDbContext([]);

        var entity = db.Model.FindEntityType(typeof(Appointment)).ShouldNotBeNull();
        entity.GetTableName().ShouldBe("appointments");
        entity.FindProperty(nameof(Appointment.Status)).ShouldNotBeNull().GetColumnType().ShouldBe("character varying(16)");
        entity.FindProperty(nameof(Appointment.Type)).ShouldNotBeNull().GetProviderClrType().ShouldBe(typeof(string));
        entity.FindProperty(nameof(Appointment.MissedReason)).ShouldNotBeNull().GetProviderClrType().ShouldBe(typeof(string));
        entity.FindProperty(nameof(Appointment.Location)).ShouldNotBeNull().GetMaxLength().ShouldBe(Appointment.MaxLocationLength);
        entity.FindProperty("CreatedAt").ShouldNotBeNull();
        entity.FindProperty("RowVersion").ShouldNotBeNull().IsConcurrencyToken.ShouldBeTrue();
        entity.FindProperty(nameof(Appointment.IsClosed)).ShouldBeNull();
        entity.GetIndexes().Select(index => index.GetDatabaseName()).ShouldBe(
            ["ix_appointments_schedule", "ix_appointments_case_id_schedule"],
            ignoreOrder: true);
    }

    [Fact]
    public void Model_RanksPrioritiesInTheirOrder() =>
        CareTaskConfiguration.PriorityRankSql.ShouldBe("CASE priority WHEN 'Low' THEN 0 WHEN 'Medium' THEN 1 WHEN 'High' THEN 2 WHEN 'Urgent' THEN 3 END");

    [Fact]
    public void Metrics_FollowTheMetricConventions()
    {
        // CreateCareBridgeMeter and CreateCareBridgeCounter throw for a name or unit that breaks the conventions.
        using var services = new ServiceCollection().AddMetrics().BuildServiceProvider();

        var metrics = new CoordinationMetrics(services.GetRequiredService<IMeterFactory>());

        metrics.ShouldNotBeNull();
    }
}
