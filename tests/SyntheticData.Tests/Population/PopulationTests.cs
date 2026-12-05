using CareBridge.SyntheticData;
using CareBridge.SyntheticData.Api;
using CareBridge.SyntheticData.Population;
using CareBridge.SyntheticData.Reset;
using SyntheticData.Tests.Support;

namespace SyntheticData.Tests.Population;

/// <summary>
/// How the generator sends the dataset and empties the databases (#99): batches that keep each case's readings together,
/// the tables a reset empties and keeps, and the settings it refuses.
/// </summary>
public sealed class PopulationTests
{
    [Fact]
    public void Batches_HoldEveryReadingOnce_EachCaseInOneBatch_InTimeOrder()
    {
        var patients = Datasets.Default.Patients;

        var batches = DemoPopulator.Batches(patients);

        batches.ShouldAllBe(batch => batch.Count > 0 && batch.Count <= MonitoringClient.MaxBatchSize);
        batches.Sum(batch => batch.Count).ShouldBe(patients.Sum(patient => patient.Readings.Count));
        foreach (var patient in patients.Where(patient => patient.Readings.Count > 0))
        {
            var batch = batches.Single(candidate => candidate.Any(reading => reading.CaseId == patient.CaseId));
            var readings = batch.Where(reading => reading.CaseId == patient.CaseId).ToList();
            readings.Count.ShouldBe(patient.Readings.Count);
            readings.Select(reading => reading.EffectiveAt).ShouldBeInOrder(SortDirection.Ascending);
        }
    }

    [Fact]
    public void Reset_EmptiesTheDemoData_AndKeepsTheSchemaHistoryAndWolverinesNodes()
    {
        (string Schema, string Name)[] tables =
        [
            ("public", "cases"),
            ("public", "__EFMigrationsHistory"),
            ("public", "projection_rebuilds"),
            ("public", "audit_records"),
            ("wolverine", "wolverine_incoming_envelopes"),
            ("wolverine", "wolverine_outgoing_envelopes"),
            ("wolverine", "wolverine_dead_letters"),
            ("wolverine", "wolverine_nodes"),
            ("wolverine", "wolverine_node_assignments"),
            ("insights", "daily_alert_counts"),
        ];

        var selected = DemoDatabaseReset.SelectTables(tables);

        selected.ShouldBe(
        [
            ("insights", "daily_alert_counts"),
            ("public", "audit_records"),
            ("public", "cases"),
            ("wolverine", "wolverine_dead_letters"),
            ("wolverine", "wolverine_incoming_envelopes"),
            ("wolverine", "wolverine_outgoing_envelopes"),
        ]);
    }

    [Fact]
    public void Reset_QuotesEveryIdentifier_InOneStatement()
    {
        var statement = DemoDatabaseReset.TruncateStatement([("public", "cases"), ("public", "odd\"name")]);

        statement.ShouldBe("TRUNCATE TABLE \"public\".\"cases\", \"public\".\"odd\"\"name\" RESTART IDENTITY CASCADE;");
    }

    [Fact]
    public void Reset_KnowsEveryContextDatabase_AndRecordsItsRunInTheBffs()
    {
        DemoDatabases.ContextDatabases.ShouldBe(
            ["care-management-db", "monitoring-db", "coordination-db", "notifications-db", "audit-db", "insights-db"],
            ignoreOrder: true);
        DemoDatabases.ContextDatabases.ShouldNotContain(DemoDatabases.BffDatabase);
    }

    [Fact]
    public void Options_ByDefault_AreValid()
    {
        new SyntheticDataOptionsValidator().Validate(null, new SyntheticDataOptions()).Succeeded.ShouldBeTrue();
    }

    [Fact]
    public void Options_OutOfRange_AreRefused_WithEverySetting()
    {
        var options = new SyntheticDataOptions
        {
            GeneratedPatients = 1000,
            MaxParallelism = 0,
            SettleTimeout = TimeSpan.Zero,
            Monitoring = new ContextApiOptions { BaseAddress = null, Scope = null },
        };

        var result = new SyntheticDataOptionsValidator().Validate(null, options);

        result.Failed.ShouldBeTrue();
        result.Failures.ShouldNotBeNull().ShouldSatisfyAllConditions(
            failures => failures.ShouldContain(failure => failure.Contains("GeneratedPatients", StringComparison.Ordinal)),
            failures => failures.ShouldContain(failure => failure.Contains("MaxParallelism", StringComparison.Ordinal)),
            failures => failures.ShouldContain(failure => failure.Contains("SettleTimeout", StringComparison.Ordinal)),
            failures => failures.ShouldContain(failure => failure.Contains("Monitoring:BaseAddress", StringComparison.Ordinal)),
            failures => failures.ShouldContain(failure => failure.Contains("Monitoring:Scope", StringComparison.Ordinal)));
    }
}
