using CareBridge.BuildingBlocks.Data;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareManagement.Api.Infrastructure.Persistence;
using CareManagement.Domain.CarePlans;
using CareManagement.Domain.Cases;
using CareManagement.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace CareManagement.Integration.Tests.Persistence;

/// <summary>
/// CareManagement.Migrator on an empty PostgreSQL database: the EF Core migrations, Wolverine's message store and the
/// demo caseload, and a second run that changes nothing.
/// </summary>
[Collection(CareManagementIntegrationTestGroup.Name)]
public sealed class MigratorTests(CareManagementIntegrationFixture fixture)
{
    /// <summary>The demo caseload of <c>DemoCaseSeeder</c>: patient reference, diagnosis, status and outcome.</summary>
    private static readonly (string PatientRef, string Diagnosis, CaseStatus Status, CaseOutcome? Outcome)[] DemoCases =
    [
        ("PT-900001", "I50.9", CaseStatus.Active, null),
        ("PT-900002", "J44.1", CaseStatus.Active, null),
        ("PT-900003", "Z48.812", CaseStatus.Active, null),
        ("PT-900004", "E11.65", CaseStatus.Active, null),
        ("PT-900005", "I21.4", CaseStatus.OnHold, null),
        ("PT-900006", "J18.9", CaseStatus.Readmitted, null),
        ("PT-900007", "N39.0", CaseStatus.Closed, CaseOutcome.GoalsMet),
        ("PT-900008", "I63.9", CaseStatus.Closed, CaseOutcome.PatientDeclined),
    ];

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task Migrator_OnEmptyDatabase_MigratesCreatesTheMessageStoreAndSeedsTheDemoCaseload()
    {
        var database = await fixture.CreateDatabaseAsync("migrator");

        (await CareManagementIntegrationFixture.MigrateAsync(database.ConnectionString, CancellationToken)).ShouldBe(0);

        await using var db = Open(database.ConnectionString);
        (await db.Database.GetPendingMigrationsAsync(CancellationToken)).ShouldBeEmpty();
        (await CareManagementIntegrationFixture.ScalarAsync(database,
            "select count(*) from information_schema.tables where table_schema = 'wolverine' and table_name = 'wolverine_outgoing_envelopes'"))
            .ShouldBe(1, "the message store holds the outbox");

        var cases = await db.Cases.AsNoTracking().ToListAsync(CancellationToken);
        cases.Select(@case => (@case.PatientRef.Value, @case.PrimaryDiagnosis.Value, @case.Status, @case.Outcome))
            .ShouldBe(DemoCases, ignoreOrder: true);

        // The fixed ids that monitoring's demo readings and the device simulator share (docs/developer/demo-data.md).
        cases.ShouldAllBe(@case => @case.Id == Guid.Parse($"0190d000-0000-7000-8000-000000{@case.PatientRef.Value.Substring(3)}"));
        cases.Single(@case => @case.PatientRef.Value == "PT-900001").Id.ShouldBe(Guid.Parse("0190d000-0000-7000-8000-000000900001"));

        // Every case has its plan: active while follow-up continues, canceled once the case ended.
        var plans = await db.CarePlansWithMilestones().AsNoTracking().ToListAsync(CancellationToken);
        plans.Count.ShouldBe(cases.Count);
        plans.Select(plan => plan.Template.Code).Distinct()
            .ShouldBe(["heart-failure", "copd", "post-surgical", "general"], ignoreOrder: true, "the demo shows every template");
        foreach (var @case in cases)
        {
            var plan = plans.Single(candidate => candidate.CaseId == @case.Id);
            plan.Status.ShouldBe(@case.Status is CaseStatus.Active or CaseStatus.OnHold ? CarePlanStatus.Active : CarePlanStatus.Canceled);
            plan.Milestones.ShouldNotBeEmpty();
        }

        // Coordinators have worked the follow-up cases: some milestones are completed and one is skipped, none is due or
        // missed yet (the API's scheduler moves those on its first run), and no plan is complete.
        var statuses = plans.SelectMany(plan => plan.Milestones).Select(milestone => milestone.Status).ToList();
        statuses.Count(status => status == MilestoneStatus.Completed).ShouldBe(7);
        statuses.Count(status => status == MilestoneStatus.Skipped).ShouldBe(1);
        statuses.ShouldNotContain(MilestoneStatus.Due);
        statuses.ShouldNotContain(MilestoneStatus.Missed);
    }

    [IntegrationFact]
    public async Task Migrator_RunTwice_ChangesNothing()
    {
        var database = await fixture.CreateDatabaseAsync("migrator_rerun");
        (await CareManagementIntegrationFixture.MigrateAsync(database.ConnectionString, CancellationToken)).ShouldBe(0);

        (await CareManagementIntegrationFixture.MigrateAsync(database.ConnectionString, CancellationToken)).ShouldBe(0);

        await using var db = Open(database.ConnectionString);
        (await db.Cases.CountAsync(CancellationToken)).ShouldBe(DemoCases.Length, "the seeder is idempotent");
        (await db.CarePlans.CountAsync(CancellationToken)).ShouldBe(DemoCases.Length);
    }

    private static CareManagementDbContext Open(string connectionString)
    {
        // The provider options of the API and the migrator: PostgreSQL 18 and snake_case names.
        var options = new DbContextOptionsBuilder<CareManagementDbContext>();
        options.UseCareBridgeNpgsql(connectionString);
        return new CareManagementDbContext(options.Options);
    }
}
