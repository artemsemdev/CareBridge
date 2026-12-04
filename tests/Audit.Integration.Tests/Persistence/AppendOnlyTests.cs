using Audit.Api.Infrastructure.Persistence;
using Audit.Api.Tests.Infrastructure;
using Audit.Integration.Tests.Infrastructure;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareManagement.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace Audit.Integration.Tests.Persistence;

/// <summary>
/// The audit log is append-only at the database level: the runtime login the API connects as reads and inserts audit
/// records, and PostgreSQL refuses it every other change, whatever the code does (docs/architecture/audit-log.md).
/// </summary>
[Collection(AuditIntegrationTestGroup.Name)]
public sealed class AppendOnlyTests(AuditIntegrationFixture fixture)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationTheory]
    [InlineData("UPDATE audit_records SET payload = '{}'")]
    [InlineData("UPDATE audit_records SET hash = previous_hash WHERE sequence = 1")]
    [InlineData("DELETE FROM audit_records")]
    [InlineData("DELETE FROM audit_records WHERE sequence = 1")]
    [InlineData("TRUNCATE audit_records")]
    [InlineData("ALTER TABLE audit_records DISABLE TRIGGER ALL")]
    [InlineData("DROP TABLE audit_records")]
    public async Task RuntimeLogin_ChangingOrRemovingRecords_IsRefusedByTheDatabase(string sql)
    {
        var database = await DatabaseWithOneRecordAsync("appendonly_denied");

        await using var connection = await database.OpenRuntimeConnectionAsync(CancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        var refused = await Should.ThrowAsync<PostgresException>(() => command.ExecuteNonQueryAsync(CancellationToken));

        refused.SqlState.ShouldBe(PostgresErrorCodes.InsufficientPrivilege);
        (await database.ScalarAsOwnerAsync("select count(*) from audit_records where payload <> '{}'::jsonb", CancellationToken)).ShouldBe(1);
    }

    [IntegrationFact]
    public async Task RuntimeLogin_ReadingAndInserting_IsAllowed()
    {
        var database = await DatabaseWithOneRecordAsync("appendonly_allowed");

        await using var connection = await database.OpenRuntimeConnectionAsync(CancellationToken);
        await using (var read = new NpgsqlCommand("SELECT count(*) FROM audit_records", connection))
        {
            Convert.ToInt64(await read.ExecuteScalarAsync(CancellationToken), System.Globalization.CultureInfo.InvariantCulture).ShouldBe(1);
        }

        await using var copy = new NpgsqlCommand(
            """
            INSERT INTO audit_records (id, sequence, event_id, event_type, event_version, source, occurred_at, recorded_at,
                subject_type, subject_id, case_id, actor_user_id, trace_id, payload, hash_version, previous_hash, hash)
            SELECT gen_random_uuid(), sequence + 1, gen_random_uuid(), event_type, event_version, source, occurred_at, recorded_at,
                subject_type, subject_id, case_id, actor_user_id, trace_id, payload, hash_version, hash, hash
            FROM audit_records WHERE sequence = 1
            """,
            connection);
        (await copy.ExecuteNonQueryAsync(CancellationToken)).ShouldBe(1);
    }

    [IntegrationFact]
    public async Task AppendOnlyHealthCheck_AsTheRuntimeLogin_IsHealthy()
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var report = await scope.ServiceProvider.GetRequiredService<HealthCheckService>()
            .CheckHealthAsync(registration => registration.Name == AppendOnlyHealthCheck.Name, CancellationToken);

        report.Entries[AppendOnlyHealthCheck.Name].Status.ShouldBe(HealthStatus.Healthy);
    }

    [IntegrationFact]
    public async Task AppendOnlyHealthCheck_AsTheOwner_IsDegraded()
    {
        var database = await fixture.CreateAuditDatabaseAsync("appendonly_owner");
        await using var api = new StandaloneAuditApi(database with { RuntimeConnectionString = database.Owner.ConnectionString }, fixture.Tokens);

        await using var scope = api.Services.CreateAsyncScope();
        var report = await scope.ServiceProvider.GetRequiredService<HealthCheckService>()
            .CheckHealthAsync(registration => registration.Name == AppendOnlyHealthCheck.Name, CancellationToken);

        report.Entries[AppendOnlyHealthCheck.Name].Status.ShouldBe(HealthStatus.Degraded);
    }

    private async Task<AuditDatabase> DatabaseWithOneRecordAsync(string prefix)
    {
        var database = await fixture.CreateAuditDatabaseAsync(prefix);
        await ChainWriter.AppendAsync(database, fixture.Services.GetRequiredService<TimeProvider>(), SyntheticEvents.Create<CaseOpened>(Guid.CreateVersion7()));
        return database;
    }
}
