using CareBridge.SyntheticData.Dataset;
using CareBridge.SyntheticData.Population;
using CsCheck;
using Monitoring.Domain.Observations;
using Monitoring.Domain.Rules;

namespace SyntheticData.Tests.Properties;

/// <summary>
/// Property-based tests (CsCheck, ADR-019 layer 2) of the synthetic data generator's invariants (#113): for any seed, day
/// and number of generated patients, the dataset is one the APIs accept and the demo can rely on. A failure prints a
/// seed; add it as <c>seed:</c> to replay the case.
/// </summary>
public sealed class DatasetProperties
{
    private const long Iterations = 200;

    /// <summary>The days insights' charts show by default (<c>QueryParameters.DefaultRangeDays</c> in Insights.Api).</summary>
    private const int InsightsDefaultRangeDays = 30;

    private static readonly RuleCatalog Rules = RuleCatalog.LoadEmbedded();

    /// <summary>Any seed, a day from 2026 to 2035, and 0 to 120 generated patients.</summary>
    private static readonly Gen<DemoDataset> Datasets = Gen.Select(
        Gen.Int,
        Gen.Int[new DateOnly(2026, 1, 1).DayNumber, new DateOnly(2035, 12, 31).DayNumber],
        Gen.Int[0, 120],
        (seed, dayNumber, generated) => DemoDatasetGenerator.Generate(seed, DateOnly.FromDayNumber(dayNumber), generated));

    [Fact]
    public void TheSameSeedAndDay_AlwaysGiveTheSameDataset() =>
        Gen.Select(Gen.Int, Gen.Int[new DateOnly(2026, 1, 1).DayNumber, new DateOnly(2035, 12, 31).DayNumber])
            .Sample((seed, dayNumber) =>
            {
                var today = DateOnly.FromDayNumber(dayNumber);
                Describe(DemoDatasetGenerator.Generate(seed, today)).ShouldBe(Describe(DemoDatasetGenerator.Generate(seed, today)));
            }, iter: 50);

    [Fact]
    public void EveryDischargeDate_IsInThePast_WithinTheHistory() =>
        Datasets.Sample(dataset =>
        {
            foreach (var patient in dataset.Patients)
            {
                patient.DischargeDate.ShouldBeLessThan(dataset.Today, patient.PatientRef);
                // The fixed caseload reaches 40 days back (PT-900007); the generated patients 30.
                var oldest = patient.Story is null && !FixedCaseload.PatientRefs.Contains(patient.PatientRef)
                    ? DemoDatasetGenerator.HistoryDays
                    : 40;
                patient.DischargeDate.ShouldBeGreaterThanOrEqualTo(dataset.Today.AddDays(-oldest), patient.PatientRef);
            }
        }, iter: Iterations);

    [Fact]
    public void EveryCase_HasExactlyOneCarePlan_TheTemplateIntakeSelects_ActiveUnlessItsEndCancelsIt() =>
        Datasets.Sample(dataset =>
        {
            foreach (var patient in dataset.Patients)
            {
                var template = CarePlanTemplates.SelectFor(patient.Diagnosis);
                patient.TemplateCode.ShouldBe(template.Code, patient.PatientRef);
                patient.Milestones.Select(milestone => milestone.Code).ShouldBe(template.Milestones.Select(milestone => milestone.Code), patient.PatientRef);

                // Intake activates the plan; only readmission and closing cancel it. So a case keeps exactly one active
                // plan unless it ends readmitted or closed, and no work is planned on a canceled plan.
                patient.Outcome.KeepsActivePlan.ShouldBe(patient.Outcome.Status is CaseEnd.Active or CaseEnd.OnHold, patient.PatientRef);
                if (patient.Tasks.Count > 0 || patient.Appointments.Count > 0)
                {
                    patient.Outcome.KeepsActivePlan.ShouldBeTrue(patient.PatientRef);
                }
            }
        }, iter: Iterations);

    [Fact]
    public void EveryReading_IsAfterDischarge_AndBeforeToday() =>
        Datasets.Sample(dataset =>
        {
            var today = Midnight(dataset.Today);
            foreach (var patient in dataset.Patients)
            {
                var discharged = Midnight(patient.DischargeDate);
                foreach (var reading in patient.Readings)
                {
                    reading.CaseId.ShouldBe(patient.CaseId);
                    reading.EffectiveAt.ShouldBeGreaterThanOrEqualTo(discharged, $"{patient.PatientRef} {reading}");
                    reading.EffectiveAt.ShouldBeLessThan(today, $"{patient.PatientRef} {reading}");
                    reading.EffectiveAt.Offset.ShouldBe(TimeSpan.Zero);
                }
            }
        }, iter: Iterations);

    [Fact]
    public void EveryReading_AndSoEveryAlert_LandsOnADayOfInsightsDefaultChart() =>
        Datasets.Sample(dataset =>
        {
            // Insights counts an alert on the day of the reading that raised it (#306), and its charts show the last 30 UTC
            // days, today included, by default (QueryParameters.DefaultRangeDays). So the whole history is on the chart.
            var firstChartDay = dataset.Today.AddDays(-(InsightsDefaultRangeDays - 1));
            foreach (var patient in dataset.Patients)
            {
                foreach (var reading in patient.Readings)
                {
                    DateOnly.FromDateTime(reading.EffectiveAt.UtcDateTime).ShouldBeGreaterThanOrEqualTo(firstChartDay, $"{patient.PatientRef} {reading}");
                }

                foreach (var episode in patient.Episodes)
                {
                    episode.Start.ShouldBeGreaterThanOrEqualTo(firstChartDay, $"{patient.PatientRef} {episode}");
                }
            }
        }, iter: Iterations);

    [Fact]
    public void EveryReading_IsAMeasurementMonitoringAccepts() =>
        Datasets.Sample(dataset =>
        {
            foreach (var reading in dataset.Patients.SelectMany(patient => patient.Readings))
            {
                var type = ObservationType.FromCode(reading.Code).Value.ShouldBeOfType<ObservationType>();
                Measurement.Create(type, reading.Value, reading.Unit).Value.ShouldBeOfType<Measurement>($"{reading}");
                reading.Source.ShouldBeOneOf("device", "manual");
            }
        }, iter: Iterations);

    [Fact]
    public void TheReadings_RaiseExactlyThePlannedAlerts() =>
        Datasets.Sample(dataset =>
        {
            var now = Midnight(dataset.Today);
            foreach (var patient in dataset.Patients)
            {
                var observations = patient.Readings.Select(reading => Observation.Record(
                        reading.CaseId,
                        Measurement.Create(ObservationType.FromCode(reading.Code).Value.ShouldBeOfType<ObservationType>(), reading.Value, reading.Unit).Value.ShouldBeOfType<Measurement>(),
                        EffectiveTime.Create(reading.EffectiveAt, now).Value.ShouldBeOfType<EffectiveTime>(),
                        reading.Source == "device" ? ObservationSource.Device : ObservationSource.Manual,
                        now).Value.ShouldBeOfType<Observation>())
                    .ToList();
                var days = observations.ToDictionary(observation => observation.Id, observation => DateOnly.FromDateTime(observation.EffectiveAt.UtcDateTime));
                var hits = Rules.Evaluate(observations, observations, now).Select(hit => (hit.Rule.Id, Day: days[hit.ObservationId])).ToList();

                foreach (var (ruleId, day) in hits)
                {
                    patient.Episodes.ShouldContain(episode => episode.RuleId == ruleId && day >= episode.Start && day <= episode.End, $"{patient.PatientRef}: unplanned {ruleId} on {day}");
                }

                foreach (var episode in patient.Episodes)
                {
                    hits.ShouldContain(hit => hit.Id == episode.RuleId && hit.Day >= episode.Start && hit.Day <= episode.End, $"{patient.PatientRef}: {episode} raises nothing");
                }
            }
        }, iter: 40);

    [Fact]
    public void Episodes_LieBetweenDischargeAndToday_OnePerRule_WithTheirHandling() =>
        Datasets.Sample(dataset =>
        {
            foreach (var patient in dataset.Patients)
            {
                patient.Episodes.Select(episode => episode.RuleId).ShouldBeUnique(patient.PatientRef);
                foreach (var episode in patient.Episodes)
                {
                    episode.Start.ShouldBeLessThanOrEqualTo(episode.End);
                    episode.Start.ShouldBeGreaterThan(patient.DischargeDate.AddDays(-1));
                    episode.End.ShouldBeLessThan(dataset.Today);
                    (episode.Handling == EpisodeHandling.Resolve).ShouldBe(episode.ResolutionNote is not null, $"{patient.PatientRef} {episode}");
                    patient.Readings.ShouldContain(reading => reading.Code == episode.Code
                        && DateOnly.FromDateTime(reading.EffectiveAt.UtcDateTime) >= episode.Start
                        && DateOnly.FromDateTime(reading.EffectiveAt.UtcDateTime) <= episode.End);
                }
            }
        }, iter: Iterations);

    [Fact]
    public void CoordinatorWork_IsDoneOnlyOnMilestonesAlreadyDue_AndAppointmentsAreInTheFuture() =>
        Datasets.Sample(dataset =>
        {
            var today = Midnight(dataset.Today);
            foreach (var patient in dataset.Patients)
            {
                foreach (var milestone in patient.Milestones.Where(milestone => milestone.Plan != MilestonePlan.LeaveOpen))
                {
                    milestone.DueDate.ShouldBeLessThan(dataset.Today, $"{patient.PatientRef} {milestone}");
                    (milestone.Plan == MilestonePlan.Skip).ShouldBe(milestone.SkipReason is not null, $"{patient.PatientRef} {milestone}");
                }

                foreach (var appointment in patient.Appointments)
                {
                    appointment.ScheduledAt.ShouldBeGreaterThan(today.AddDays(1).AddTicks(-1), $"{patient.PatientRef} {appointment}");
                    appointment.ScheduledAt.ShouldBeLessThan(today.AddDays(365));
                    if (appointment.MilestoneCode is { } code)
                    {
                        CarePlanTemplates.SelectFor(patient.Diagnosis).Milestones.ShouldContain(milestone => milestone.Code == code && milestone.IsAppointment);
                    }
                }
            }
        }, iter: Iterations);

    [Fact]
    public void Outcomes_CarryTheirReasons_AndEveryCaseHasItsFixedId() =>
        Datasets.Sample(dataset =>
        {
            dataset.Patients.Select(patient => patient.CaseId).ShouldBeUnique();
            foreach (var patient in dataset.Patients)
            {
                patient.CaseId.ShouldBe(DemoCaseIds.CaseIdOf(patient.PatientRef));
                (patient.Outcome.Status == CaseEnd.OnHold).ShouldBe(patient.Outcome.HoldReason is not null, patient.PatientRef);
                (patient.Outcome.Status == CaseEnd.Closed).ShouldBe(patient.Outcome.ClosedOutcome is not null, patient.PatientRef);
            }
        }, iter: Iterations);

    [Fact]
    public void FreeText_IsVisiblySynthetic() =>
        Datasets.Sample(dataset =>
        {
            foreach (var patient in dataset.Patients.Where(patient => !FixedCaseload.PatientRefs.Contains(patient.PatientRef)))
            {
                patient.PatientRef.ShouldMatch("^PT-9[0-9]{5}$");
                patient.Tasks.ShouldAllBe(task => task.Description.StartsWith("Synthetic demo", StringComparison.Ordinal));
                patient.Appointments.ShouldAllBe(appointment => appointment.Location.StartsWith("Synthetic Demo", StringComparison.Ordinal));
                patient.Episodes.Where(episode => episode.ResolutionNote != null).ShouldAllBe(episode => episode.ResolutionNote!.StartsWith("Synthetic demo", StringComparison.Ordinal));
                patient.Milestones.Where(milestone => milestone.SkipReason != null).ShouldAllBe(milestone => milestone.SkipReason!.StartsWith("Synthetic demo", StringComparison.Ordinal));
                (patient.Outcome.HoldReason ?? "Synthetic demo").ShouldStartWith("Synthetic demo");
            }
        }, iter: Iterations);

    [Fact]
    public void Batches_PartitionTheReadings_EachCaseInOneBatch() =>
        Datasets.Sample(dataset =>
        {
            var batches = DemoPopulator.Batches(dataset.Patients);

            batches.ShouldAllBe(batch => batch.Count > 0 && batch.Count <= CareBridge.SyntheticData.Api.MonitoringClient.MaxBatchSize);
            batches.Sum(batch => batch.Count).ShouldBe(dataset.Patients.Sum(patient => patient.Readings.Count));
            batches.SelectMany(batch => batch.Select(reading => reading.CaseId).Distinct()).ShouldBeUnique();
        }, iter: Iterations);

    private static DateTimeOffset Midnight(DateOnly day) => new(day.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

    private static List<string> Describe(DemoDataset dataset) =>
    [
        .. dataset.Patients.Select(patient => string.Join(
            " | ",
            patient with { Milestones = [], Readings = [], Episodes = [], Tasks = [], Appointments = [] },
            string.Join(";", patient.Milestones),
            string.Join(";", patient.Readings),
            string.Join(";", patient.Episodes),
            string.Join(";", patient.Tasks),
            string.Join(";", patient.Appointments))),
    ];
}
