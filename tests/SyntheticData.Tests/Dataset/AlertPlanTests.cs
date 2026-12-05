using CareBridge.SyntheticData.Dataset;
using Monitoring.Domain.Observations;
using Monitoring.Domain.Rules;
using SyntheticData.Tests.Support;

namespace SyntheticData.Tests.Dataset;

/// <summary>
/// The readings raise exactly the alerts the dataset plans (#99): run through monitoring's own rules, every hit falls on a
/// day of an episode of the same rule, and every episode gets a hit. The generator then waits for those alerts and no
/// others, and the demo shows only the alerts its story needs.
/// </summary>
public sealed class AlertPlanTests
{
    private static readonly RuleCatalog Rules = RuleCatalog.LoadEmbedded();

    [Theory]
    [MemberData(nameof(Datasets.SeedsAndDays), MemberType = typeof(Datasets))]
    public void EveryHit_IsAPlannedEpisode_AndEveryEpisodeIsHit(int seed, DateOnly today)
    {
        var dataset = DemoDatasetGenerator.Generate(seed, today);

        foreach (var patient in dataset.Patients)
        {
            var hits = Evaluate(patient, today);

            foreach (var (ruleId, day) in hits)
            {
                patient.Episodes.ShouldContain(
                    episode => episode.RuleId == ruleId && day >= episode.Start && day <= episode.End,
                    $"{patient.PatientRef}: {ruleId} on {day:yyyy-MM-dd} is not a planned episode.");
            }

            foreach (var episode in patient.Episodes)
            {
                hits.ShouldContain(
                    hit => hit.RuleId == episode.RuleId && hit.Day >= episode.Start && hit.Day <= episode.End,
                    $"{patient.PatientRef}: the episode {episode} raises no alert.");
            }
        }
    }

    [Theory]
    [MemberData(nameof(Datasets.SeedsAndDays), MemberType = typeof(Datasets))]
    public void EveryReading_IsAValidMeasurement_ThatMonitoringAccepts(int seed, DateOnly today)
    {
        var now = Midnight(today);

        foreach (var reading in DemoDatasetGenerator.Generate(seed, today).Patients.SelectMany(patient => patient.Readings))
        {
            var type = ObservationType.FromCode(reading.Code).Value.ShouldBeOfType<ObservationType>();
            Measurement.Create(type, reading.Value, reading.Unit).Value.ShouldBeOfType<Measurement>($"{reading}");
            EffectiveTime.Create(reading.EffectiveAt, now).Value.ShouldBeOfType<EffectiveTime>($"{reading}");
            reading.Source.ShouldBeOneOf("device", "manual");
        }
    }

    /// <summary>
    /// The rule hits of a patient's readings, each with the day of the reading that completed it: the readings are
    /// recorded in one batch, as the generator sends them (DemoPopulator.Batches keeps a case's readings together).
    /// </summary>
    private static List<(string RuleId, DateOnly Day)> Evaluate(DemoPatient patient, DateOnly today)
    {
        var now = Midnight(today);
        var observations = patient.Readings.Select(reading => Observation.Record(
                reading.CaseId,
                Measurement.Create(ObservationType.FromCode(reading.Code).Value.ShouldBeOfType<ObservationType>(), reading.Value, reading.Unit).Value.ShouldBeOfType<Measurement>(),
                EffectiveTime.Create(reading.EffectiveAt, now).Value.ShouldBeOfType<EffectiveTime>(),
                reading.Source == "device" ? ObservationSource.Device : ObservationSource.Manual,
                now).Value.ShouldBeOfType<Observation>())
            .ToList();
        var byId = observations.ToDictionary(observation => observation.Id);

        return
        [
            .. Rules.Evaluate(observations, observations, now)
                .Select(hit => (hit.Rule.Id, DateOnly.FromDateTime(byId[hit.ObservationId].EffectiveAt.UtcDateTime))),
        ];
    }

    private static DateTimeOffset Midnight(DateOnly day) => new(day.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
}
