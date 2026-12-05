using CareBridge.DeviceSimulator.Scenarios;
using CareBridge.SyntheticData.Dataset;
using CareManagement.Domain.Cases;
using CareManagement.Migrator;
using SyntheticData.Tests.Support;
using VitalSign = CareBridge.SyntheticData.Dataset.VitalSign;

namespace SyntheticData.Tests.Dataset;

/// <summary>
/// The fixed caseload stays lined up (#99, docs/developer/demo-data.md): the same patients, ids, diagnoses, discharge
/// dates, statuses and milestone work as care management's demo seeder, and the story patients continue as the device
/// simulator's scenarios. The E2E suite relies on these ids.
/// </summary>
public sealed class FixedCaseloadTests
{
    /// <summary>Each story scenario and the device simulator scenario that continues it.</summary>
    private static readonly Dictionary<string, (string PatientRef, string SimulatorScenario)> Stories = new(StringComparer.Ordinal)
    {
        [StoryScenarios.DeterioratingHeartFailure] = ("PT-900001", Scenario.DeterioratingHeartFailure),
        [StoryScenarios.CopdRecovery] = ("PT-900002", Scenario.Stable),
        [StoryScenarios.MissedReadings] = ("PT-900004", Scenario.MissedReadings),
    };

    [Fact]
    public void FixedCaseload_IsCareManagementsDemoCaseload()
    {
        var patients = FixedCaseload.Build(Datasets.Today);

        patients.Select(patient => patient.PatientRef).ShouldBe(DemoCaseSeeder.Cases.Select(demoCase => demoCase.PatientRef));
        foreach (var (patient, demoCase) in patients.Zip(DemoCaseSeeder.Cases))
        {
            patient.ShouldSatisfyAllConditions(
                () => patient.CaseId.ShouldBe(DemoCaseSeeder.CaseIdOf(demoCase.PatientRef)),
                () => patient.Diagnosis.ShouldBe(demoCase.PrimaryDiagnosis),
                () => patient.DischargeDate.ShouldBe(Datasets.Today.AddDays(-demoCase.DaysSinceDischarge)),
                () => patient.Outcome.Status.ToString().ShouldBe(demoCase.Status.ToString()),
                () => patient.Outcome.ClosedOutcome.ShouldBe(demoCase.Outcome is { } outcome ? JsonName(outcome) : null),
                () => Codes(patient, MilestonePlan.Complete).ShouldBe(demoCase.Completed ?? [], ignoreOrder: true),
                () => Codes(patient, MilestonePlan.Skip).ShouldBe(demoCase.Skipped is null ? [] : [demoCase.Skipped]));
        }
    }

    [Fact]
    public void EveryPatient_HasTheFixedIdOfItsReference()
    {
        foreach (var patient in Datasets.Default.Patients)
        {
            patient.CaseId.ShouldBe(DemoCaseSeeder.CaseIdOf(patient.PatientRef));
            patient.CaseId.ShouldBe(DemoPatients.CaseIdOf(patient.PatientRef));
        }

        Datasets.Default.Patients.Select(patient => patient.CaseId).ShouldBeUnique();
        Datasets.Default.Patients.Select(patient => patient.PatientRef).ShouldBeUnique();
        Datasets.Default.Patients.ShouldAllBe(patient => patient.PatientRef.StartsWith("PT-9", StringComparison.Ordinal) && patient.PatientRef.Length == 9);
    }

    [Fact]
    public void DeviceSimulatorPatients_AreInTheFixedCaseload_WithTheSameIds()
    {
        var patients = FixedCaseload.Build(Datasets.Today).ToDictionary(patient => patient.PatientRef, StringComparer.Ordinal);

        foreach (var simulated in DemoPatients.All)
        {
            patients.ShouldContainKey(simulated.PatientRef);
            patients[simulated.PatientRef].CaseId.ShouldBe(simulated.CaseId);
            simulated.Condition.ShouldContain(patients[simulated.PatientRef].Diagnosis);
        }
    }

    [Fact]
    public void StoryPatients_HaveTheirScenarios_AndTheDeviceSimulatorContinuesEach()
    {
        var stories = Datasets.Default.Patients.Where(patient => patient.Story is not null).ToList();

        stories.Select(patient => patient.Story).ShouldBe(StoryScenarios.All);
        foreach (var patient in stories)
        {
            var (patientRef, simulatorScenario) = Stories[patient.Story!];
            patient.PatientRef.ShouldBe(patientRef);
            DemoPatients.All.Single(simulated => simulated.PatientRef == patientRef).Scenario.Name.ShouldBe(simulatorScenario);
        }
    }

    [Fact]
    public void DeterioratingHeartFailure_LeavesTwoOpenAlerts_ForTheWorkQueue()
    {
        var patient = Story(StoryScenarios.DeterioratingHeartFailure);

        patient.Episodes.Select(episode => episode.RuleId).ShouldBe(["trend.weight-gain", "threshold.systolic-blood-pressure"], ignoreOrder: true);
        patient.Episodes.ShouldAllBe(episode => episode.Handling == EpisodeHandling.LeaveOpen);
        var weights = patient.Readings.Where(reading => reading.Code == VitalSign.BodyWeight.Code).Select(reading => reading.Value).ToList();
        (weights[^1] - weights[0]).ShouldBeGreaterThan(VitalSign.WeightGainWithin48Hours);
    }

    [Fact]
    public void CopdRecovery_ResolvesItsDip_AndBooksThePulmonologyVisit()
    {
        var patient = Story(StoryScenarios.CopdRecovery);

        var episode = patient.Episodes.ShouldHaveSingleItem();
        episode.RuleId.ShouldBe("threshold.oxygen-saturation");
        episode.Handling.ShouldBe(EpisodeHandling.Resolve);
        patient.Readings.Where(reading => reading.Code == VitalSign.OxygenSaturation.Code).Last().Value.ShouldBeGreaterThanOrEqualTo(94m);
        patient.Appointments.ShouldHaveSingleItem().MilestoneCode.ShouldBe("pulmonology-follow-up");
    }

    [Fact]
    public void MissedReadings_StopDaysAgo_AndACallTaskWaits()
    {
        var patient = Story(StoryScenarios.MissedReadings);

        DateOnly.FromDateTime(patient.Readings.Max(reading => reading.EffectiveAt).UtcDateTime).ShouldBeLessThan(Datasets.Today.AddDays(-3));
        patient.Tasks.ShouldHaveSingleItem().Title.ShouldContain("missing glucose readings");
        patient.Episodes.ShouldHaveSingleItem().Handling.ShouldBe(EpisodeHandling.Resolve);
    }

    private static DemoPatient Story(string scenario) => Datasets.Default.Patients.Single(patient => patient.Story == scenario);

    private static List<string> Codes(DemoPatient patient, MilestonePlan plan) =>
        [.. patient.Milestones.Where(milestone => milestone.Plan == plan).Select(milestone => milestone.Code)];

    /// <summary>The API's name of an outcome: camelCase, as its JSON enum converter writes it.</summary>
    private static string JsonName(CaseOutcome outcome) => char.ToLowerInvariant(outcome.ToString()[0]) + outcome.ToString()[1..];
}
