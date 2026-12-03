using CareBridge.DeviceSimulator.Scenarios;

namespace DeviceSimulator.Tests.Scenarios;

/// <summary>
/// The scenarios as data and the readings they generate: deterministic for a seed, inside the plausible ranges, and
/// shaped as each scenario promises.
/// </summary>
public sealed class ScenarioGeneratorTests
{
    private const int Seed = 73;

    private static readonly TimeSpan SampleInterval = TimeSpan.FromHours(2);

    /// <summary>
    /// The plausible ranges of monitoring's observation types (Monitoring.Domain's <c>ObservationType</c>), copied as test
    /// data because the simulator references no context: a reading outside them would be refused with a 400.
    /// </summary>
    private static readonly (string Code, string Unit, decimal Minimum, decimal Maximum)[] Ranges =
    [
        ("8867-4", "/min", 20m, 300m),
        ("8480-6", "mm[Hg]", 40m, 300m),
        ("8462-4", "mm[Hg]", 20m, 200m),
        ("59408-5", "%", 50m, 100m),
        ("29463-7", "kg", 20m, 350m),
        ("2339-0", "mg/dL", 20m, 600m),
        ("8310-5", "Cel", 30m, 45m),
    ];

    /// <summary>Gets <see cref="Ranges"/> as theory data.</summary>
    public static TheoryData<string, string, decimal, decimal> PlausibleRanges
    {
        get
        {
            var data = new TheoryData<string, string, decimal, decimal>();
            foreach (var (code, unit, minimum, maximum) in Ranges)
            {
                data.Add(code, unit, minimum, maximum);
            }

            return data;
        }
    }

    /// <summary>Gets every demo patient's reference.</summary>
    public static TheoryData<string> PatientRefs => [.. DemoPatients.All.Select(patient => patient.PatientRef)];

    [Fact]
    public void Generate_SameSeed_GivesTheSameReadings()
    {
        foreach (var patient in DemoPatients.All)
        {
            var first = Values(ScenarioGenerator.Generate(patient, Seed, SampleInterval, 0, 200));
            var second = Values(ScenarioGenerator.Generate(patient, Seed, SampleInterval, 0, 200));

            second.ShouldBe(first, patient.PatientRef);
        }
    }

    [Fact]
    public void Generate_InChunks_GivesTheSameReadingsAsInOneGo()
    {
        foreach (var patient in DemoPatients.All)
        {
            var whole = Values(ScenarioGenerator.Generate(patient, Seed, SampleInterval, 0, 120));
            var chunked = Enumerable.Range(0, 120 / 7 + 1)
                .SelectMany(chunk => ScenarioGenerator.Generate(patient, Seed, SampleInterval, chunk * 7, Math.Min((chunk + 1) * 7, 120)))
                .ToList();

            Values(chunked).ShouldBe(whole, patient.PatientRef);
        }
    }

    [Fact]
    public void Generate_AnotherSeed_GivesOtherReadings()
    {
        var patient = DemoPatients.HeartFailure;

        var first = Values(ScenarioGenerator.Generate(patient, Seed, SampleInterval, 0, 36));
        var other = Values(ScenarioGenerator.Generate(patient, Seed + 1, SampleInterval, 0, 36));

        other.ShouldNotBe(first);
    }

    [Fact]
    public void Generate_KnownSeed_GivesTheRecordedFirstSample()
    {
        // Pins the generator: a change to the noise or the rounding changes the demo, so it must be deliberate.
        var readings = ScenarioGenerator.Generate(DemoPatients.HeartFailure, Seed, SampleInterval, 0, 1).ToList();

        readings.Select(reading => reading.Vital.Code).ShouldBe(["29463-7", "8867-4", "59408-5", "8480-6", "8462-4"]);
        readings.ShouldAllBe(reading => reading.Sample == 0 && reading.Elapsed == TimeSpan.Zero && reading.Offset == TimeSpan.Zero);
        readings[0].Value.ShouldBeInRange(84.65m, 84.95m);
        readings[1].Value.ShouldBeInRange(73m, 79m);
        readings[2].Value.ShouldBeInRange(95m, 97m);
    }

    [Fact]
    public void Noise_StaysWithinItsAmplitudeAndAveragesNearZero()
    {
        var noise = Enumerable.Range(0, 10_000)
            .Select(sample => ScenarioGenerator.Noise(Seed, "PT-900001", "8867-4", sample, 3m))
            .ToList();

        noise.ShouldAllBe(value => value >= -3m && value <= 3m);
        Math.Abs(noise.Average()).ShouldBeLessThan(0.1m);
        noise.Distinct().Count().ShouldBeGreaterThan(9_000, "the samples are independent");
    }

    [Theory]
    [MemberData(nameof(PlausibleRanges))]
    public void Generate_EveryReading_IsInsideThePlausibleRangeWithTheRightUnit(string code, string unit, decimal minimum, decimal maximum)
    {
        // Ten cycles of every patient, at several seeds.
        var readings = DemoPatients.All
            .SelectMany(patient => new[] { 1, Seed, 2026, int.MaxValue }
                .SelectMany(seed => ScenarioGenerator.Generate(patient, seed, SampleInterval, 0, 360)))
            .Where(reading => reading.Vital.Code == code)
            .ToList();

        readings.ShouldNotBeEmpty();
        readings.ShouldAllBe(reading => reading.Vital.Unit == unit);
        readings.ShouldAllBe(reading => reading.Value >= minimum && reading.Value <= maximum);
    }

    [Fact]
    public void VitalSigns_AreTheSevenObservationTypesOfMonitoring()
    {
        VitalSign.All.Select(vital => (vital.Code, vital.Unit, vital.Minimum, vital.Maximum)).ShouldBe(Ranges, ignoreOrder: true);
    }

    [Fact]
    public void Report_RoundsToTheDevicesDecimalsAndClampsToTheRange()
    {
        VitalSign.BodyWeight.Report(84.849m).ShouldBe(84.8m);
        VitalSign.BodyWeight.Report(84.85m).ShouldBe(84.9m);
        VitalSign.HeartRate.Report(76.5m).ShouldBe(77m);
        VitalSign.OxygenSaturation.Report(100.4m).ShouldBe(100m);
        VitalSign.OxygenSaturation.Report(12m).ShouldBe(50m);
    }

    [Fact]
    public void DeterioratingHeartFailure_GainsMoreThan2KgWithin48Hours()
    {
        // The trend rule (#70): a gain of more than 2 kg within 48 hours.
        var weights = ScenarioGenerator.Generate(DemoPatients.HeartFailure, Seed, SampleInterval, 0, 36)
            .Where(reading => reading.Vital == VitalSign.BodyWeight)
            .ToList();

        var crossing = weights
            .SelectMany(later => weights
                .Where(earlier => earlier.Offset < later.Offset && later.Offset - earlier.Offset <= TimeSpan.FromHours(48))
                .Select(earlier => (Earlier: earlier, Later: later)))
            .Where(pair => pair.Later.Value - pair.Earlier.Value > 2m)
            .OrderBy(pair => pair.Later.Offset)
            .FirstOrDefault();

        crossing.Later.ShouldNotBeNull("the weight gains more than 2 kg within some 48 hours of the cycle");
        crossing.Later.Offset.ShouldBeLessThanOrEqualTo(TimeSpan.FromHours(54), "the threshold is crossed within the scenario's window");
        weights.Where(reading => reading.Offset <= TimeSpan.FromHours(6)).ShouldAllBe(reading => reading.Value <= 85m, "flat at first");
    }

    [Fact]
    public void DeterioratingHeartFailure_ThenTheHeartRateRisesAndTheSpO2Falls()
    {
        var readings = ScenarioGenerator.Generate(DemoPatients.HeartFailure, Seed, SampleInterval, 0, 36).ToList();
        IEnumerable<decimal> Of(VitalSign vital, int fromHour, int toHour) => readings
            .Where(reading => reading.Vital == vital
                && reading.Offset >= TimeSpan.FromHours(fromHour) && reading.Offset < TimeSpan.FromHours(toHour))
            .Select(reading => reading.Value);

        Of(VitalSign.HeartRate, 0, 42).ShouldAllBe(value => value >= 50m && value <= 120m, "in range before the decline");
        Of(VitalSign.OxygenSaturation, 0, 42).ShouldAllBe(value => value >= 94m, "in range before the decline");
        Of(VitalSign.HeartRate, 66, 72).ShouldAllBe(value => value >= 100m, "the heart rate has risen by about 30 /min");
        Of(VitalSign.OxygenSaturation, 58, 72).ShouldAllBe(value => value < 94m, "the SpO2 is below 94 %");
        Of(VitalSign.OxygenSaturation, 66, 72).ShouldContain(value => value < 90m, "the SpO2 dips below 90 %");
    }

    [Theory]
    [InlineData("PT-900002")]
    [InlineData("PT-900003")]
    [InlineData("PT-900004")]
    public void OtherScenarios_StayInsideTheAlertThresholds(string patientRef)
    {
        // The legacy thresholds (tests/AcceptanceCases/caregap/threshold-evaluator.json): only PT-900001 should alert.
        var patient = DemoPatients.All.Single(candidate => candidate.PatientRef == patientRef);

        var readings = new[] { 1, Seed, 2026 }
            .SelectMany(seed => ScenarioGenerator.Generate(patient, seed, SampleInterval, 0, 360))
            .ToList();

        readings.ShouldNotBeEmpty();
        readings.ShouldAllBe(reading => WithinThresholds(reading.Vital.Code, reading.Value), patientRef);
    }

    [Fact]
    public void MissedReadings_SendNothingInTheGapsAndEverySignalOutsideThem()
    {
        var patient = DemoPatients.Diabetes;
        patient.Scenario.Name.ShouldBe(Scenario.MissedReadings);

        var bySample = ScenarioGenerator.Generate(patient, Seed, SampleInterval, 0, 72)
            .GroupBy(reading => reading.Sample)
            .ToDictionary(group => group.Key, group => group.ToList());

        for (var sample = 0L; sample < 72; sample++)
        {
            var offset = TimeSpan.FromTicks((SampleInterval * sample).Ticks % DemoPatients.Cycle.Ticks);
            var inGap = (offset >= TimeSpan.FromHours(18) && offset < TimeSpan.FromHours(42))
                || (offset >= TimeSpan.FromHours(54) && offset < TimeSpan.FromHours(60));

            if (inGap)
            {
                bySample.ShouldNotContainKey(sample, $"sample {sample} at {offset} is in a gap");
            }
            else
            {
                bySample[sample].Count.ShouldBe(2, $"sample {sample} at {offset}: glucose and weight");
            }
        }
    }

    [Fact]
    public void Generate_RepeatsTheCycle()
    {
        var samplesPerCycle = DemoPatients.Cycle / SampleInterval;
        var second = ScenarioGenerator.Generate(DemoPatients.HeartFailure, Seed, SampleInterval, (long)samplesPerCycle, (long)samplesPerCycle + 1).ToList();

        second.ShouldAllBe(reading => reading.Offset == TimeSpan.Zero && reading.Elapsed == DemoPatients.Cycle);
        second.Single(reading => reading.Vital == VitalSign.BodyWeight).Value.ShouldBeInRange(84.6m, 85m, "back at the baseline");
    }

    [Fact]
    public void DemoPatients_AreTheDocumentedSyntheticCaseload()
    {
        // docs/developer/demo-data.md: the same literals are in care-management's and monitoring's seeders.
        DemoPatients.All.Select(patient => (patient.PatientRef, patient.CaseId, patient.Scenario.Name)).ShouldBe(
        [
            ("PT-900001", Guid.Parse("0190d000-0000-7000-8000-000000900001"), Scenario.DeterioratingHeartFailure),
            ("PT-900002", Guid.Parse("0190d000-0000-7000-8000-000000900002"), Scenario.Stable),
            ("PT-900003", Guid.Parse("0190d000-0000-7000-8000-000000900003"), Scenario.Stable),
            ("PT-900004", Guid.Parse("0190d000-0000-7000-8000-000000900004"), Scenario.MissedReadings),
        ]);
        DemoPatients.All.ShouldAllBe(patient => patient.Scenario.Cycle == DemoPatients.Cycle);
    }

    [Theory]
    [MemberData(nameof(PatientRefs))]
    public void Generate_IsInputChecked(string patientRef)
    {
        var patient = DemoPatients.All.Single(candidate => candidate.PatientRef == patientRef);

        Should.Throw<ArgumentOutOfRangeException>(() => ScenarioGenerator.Generate(patient, Seed, TimeSpan.Zero, 0, 1));
        Should.Throw<ArgumentOutOfRangeException>(() => ScenarioGenerator.Generate(patient, Seed, SampleInterval, -1, 1));
        Should.Throw<ArgumentNullException>(() => ScenarioGenerator.Generate(null!, Seed, SampleInterval, 0, 1));
    }

    private static List<(long Sample, string Code, decimal Value)> Values(IEnumerable<GeneratedReading> readings) =>
        [.. readings.Select(reading => (reading.Sample, reading.Vital.Code, reading.Value))];

    private static bool WithinThresholds(string code, decimal value) => code switch
    {
        "8480-6" => value <= 140m,
        "8867-4" => value is >= 50m and <= 120m,
        "59408-5" => value >= 94m,
        "2339-0" => value is >= 70m and <= 300m,
        "8310-5" => value <= 38.5m,
        _ => true,
    };
}
