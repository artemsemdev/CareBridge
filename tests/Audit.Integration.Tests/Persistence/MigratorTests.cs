using Audit.Api.Infrastructure.Persistence;
using Audit.Api.Tests.Infrastructure;
using Audit.Integration.Tests.Infrastructure;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Containers;
using Microsoft.EntityFrameworkCore;

namespace Audit.Integration.Tests.Persistence;

/// <summary>
/// Audit.Migrator on an empty PostgreSQL database: the EF Core migrations (the audit table, the writer role and its
/// grants), Wolverine's message store, the writer role's rights on it and the runtime login; a second run that changes
/// nothing; and a runtime login it refuses.
/// </summary>
[Collection(AuditIntegrationTestGroup.Name)]
public sealed class MigratorTests(AuditIntegrationFixture fixture)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task Migrator_OnEmptyDatabase_MigratesCreatesTheMessageStoreAndTheRuntimeLogin()
    {
        var database = await fixture.CreateAuditDatabaseAsync("migrator");

        await using var db = database.OpenOwnerContext();
        (await db.Database.GetPendingMigrationsAsync(CancellationToken)).ShouldBeEmpty();
        (await db.AuditRecords.CountAsync(CancellationToken)).ShouldBe(0, "no seed data: the log holds only what the contexts publish");
        (await database.ScalarAsOwnerAsync(
            "select count(*) from information_schema.tables where table_schema = 'wolverine' and table_name = 'wolverine_incoming_envelopes'", CancellationToken))
            .ShouldBe(1, "the message store holds the inbox");
        (await database.ScalarAsOwnerAsync(
            $"select count(*) from pg_auth_members m join pg_roles r on r.oid = m.roleid join pg_roles u on u.oid = m.member where r.rolname = '{AppendOnlyAccess.WriterRole}' and u.rolname = '{database.RuntimeLogin}'", CancellationToken))
            .ShouldBe(1, "the runtime login is a member of the writer role");
        (await database.ScalarAsOwnerAsync(
            $"select count(*) from pg_roles where rolname = '{database.RuntimeLogin}' and rolcanlogin and not rolsuper and not rolcreaterole and not rolcreatedb", CancellationToken))
            .ShouldBe(1, "the runtime login can sign in and nothing more");
    }

    [IntegrationFact]
    public async Task Migrator_RunTwice_ChangesNothing_AndKeepsTheLoginWorking()
    {
        var database = await fixture.CreateAuditDatabaseAsync("migrator_rerun");
        var password = new Npgsql.NpgsqlConnectionStringBuilder(database.RuntimeConnectionString).Password;

        (await AuditDatabase.MigrateAsync(database.Owner.ConnectionString, database.RuntimeLogin, password, CancellationToken)).ShouldBe(0);

        await using var db = database.OpenOwnerContext();
        (await db.Database.GetPendingMigrationsAsync(CancellationToken)).ShouldBeEmpty();
        await using var runtime = database.OpenRuntimeContext();
        (await runtime.AuditRecords.CountAsync(CancellationToken)).ShouldBe(0, "the login still signs in with its password");
    }

    [IntegrationFact]
    public async Task Migrator_WithoutARuntimePassword_CreatesNoLogin()
    {
        var database = await fixture.CreateDatabaseAsync("migrator_nologin");

        (await AuditDatabase.MigrateAsync(database.ConnectionString, "audit_api_never_created", null, CancellationToken)).ShouldBe(0);

        (await Scalar(database, "select count(*) from pg_roles where rolname = 'audit_api_never_created'")).ShouldBe(0);
        (await Scalar(database, $"select count(*) from pg_roles where rolname = '{AppendOnlyAccess.WriterRole}'")).ShouldBe(1);
    }

    [IntegrationTheory]
    [InlineData("postgres")]
    [InlineData("Not-A-Role")]
    public async Task Migrator_RuntimeLoginThatIsTheOwnerOrNotARoleName_Fails(string login)
    {
        var database = await fixture.CreateDatabaseAsync("migrator_badlogin");

        (await AuditDatabase.MigrateAsync(database.ConnectionString, login, GeneratedSecret.Create("Pg"), CancellationToken)).ShouldBe(1);
    }

    private static async Task<long> Scalar(PostgresDatabase database, string sql)
    {
        await using var connection = await database.OpenConnectionAsync(CancellationToken);
        await using var command = new Npgsql.NpgsqlCommand(sql, connection);
        return Convert.ToInt64(await command.ExecuteScalarAsync(CancellationToken), System.Globalization.CultureInfo.InvariantCulture);
    }
}
