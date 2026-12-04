using System.Diagnostics.Metrics;
using System.Net;
using Audit.Api.Infrastructure.Persistence;
using Audit.Api.Infrastructure.Persistence.Migrations;
using Audit.Api.Infrastructure.Telemetry;
using Audit.Domain.Records;
using CareBridge.BuildingBlocks.Testing.Categories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Audit.Api.Tests.Infrastructure;

/// <summary>
/// The platform wiring of the host: ServiceDefaults' health endpoints, the DbContext with the CareBridge conventions and
/// migrations that match the model, and the context's meter.
/// </summary>
[Collection(AuditApiTestGroup.Name)]
public sealed class HostWiringTests(AuditApiFactory factory)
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
        // dotnet ef migrations add <Name> --project src/Contexts/Audit/Audit.Api --output-dir Infrastructure/Persistence/Migrations
        using var db = new AuditDesignTimeDbContextFactory().CreateDbContext([]);

        db.Database.HasPendingModelChanges().ShouldBeFalse();
    }

    [Fact]
    public void Model_MapsAuditRecordsOutsideTheUpdateConventions()
    {
        using var db = new AuditDesignTimeDbContextFactory().CreateDbContext([]);

        var entity = db.Model.FindEntityType(typeof(AuditRecord)).ShouldNotBeNull();
        entity.GetTableName().ShouldBe(AuditRecordConfiguration.TableName);
        entity.FindProperty(nameof(AuditRecord.Payload)).ShouldNotBeNull().GetColumnType().ShouldBe("jsonb");
        entity.FindProperty(nameof(AuditRecord.Hash)).ShouldNotBeNull().GetColumnType().ShouldBe("character(64)");

        // Never updated: no concurrency token, no created/updated columns (its own fields say who and when).
        entity.GetProperties().ShouldNotContain(property => property.IsConcurrencyToken);
        entity.FindProperty("UpdatedAt").ShouldBeNull();
        entity.GetIndexes().Single(index => index.GetDatabaseName() == "ux_audit_records_sequence").IsUnique.ShouldBeTrue();
        entity.GetIndexes().Single(index => index.GetDatabaseName() == "ux_audit_records_event_id").IsUnique.ShouldBeTrue();
    }

    [Fact]
    public void AppendOnlyMigration_GrantsWhatAppendOnlyAccessDescribes()
    {
        // The migration keeps its own copy of the SQL, so it never changes once applied; the two must agree.
        Normalize(_20261204131418_AppendOnlyAuditRecords.GrantAppendOnly).ShouldBe(Normalize(AppendOnlyAccess.GrantAppendOnlySql));
        Normalize(_20261204131418_AppendOnlyAuditRecords.CreateWriterRole).ShouldBe(Normalize(AppendOnlyAccess.CreateWriterRoleSql));
    }

    [Fact]
    public void Metrics_FollowTheMetricConventions()
    {
        // CreateCareBridgeMeter and CreateCareBridgeCounter throw for a name or unit that breaks the conventions.
        using var services = new ServiceCollection().AddMetrics().BuildServiceProvider();

        var metrics = new AuditMetrics(services.GetRequiredService<IMeterFactory>());

        metrics.ShouldNotBeNull();
    }

    private static string Normalize(string sql) => string.Join('\n', sql.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0));
}
