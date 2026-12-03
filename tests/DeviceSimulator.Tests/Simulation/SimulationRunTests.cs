using CareBridge.DeviceSimulator.Monitoring;
using CareBridge.DeviceSimulator.Scenarios;
using CareBridge.DeviceSimulator.Simulation;

namespace DeviceSimulator.Tests.Simulation;

/// <summary>
/// The run: compressed scenario time, effective times never in the future, batches of at most 500 readings with a fresh
/// key, the same key on a retry, and a bounded queue.
/// </summary>
public sealed class SimulationRunTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    // Readings per sample of all four patients: 5 + 2 + 4 + 2, or 5 + 2 + 4 when PT-900004 is in a gap.
    private const int ReadingsPerSample = 13;

    [Fact]
    public void Advance_AtTheStart_TakesTheFirstSampleOfEveryPatient()
    {
        var run = new SimulationRun(DemoPatients.All, Options(), Start);

        var (queued, dropped) = run.Advance(Start);

        queued.ShouldBe(ReadingsPerSample);
        dropped.ShouldBe(0);
        run.NextSample.ShouldBe(1);
        run.Pending.ShouldBe(ReadingsPerSample);
    }

    [Fact]
    public void Advance_CompressesScenarioTimeBySpeedFactor()
    {
        // 2 h samples at 2880x: one sample every 2.5 s, 48 h of scenario time in a minute.
        var run = new SimulationRun(DemoPatients.All, Options(), Start);

        run.Advance(Start + TimeSpan.FromSeconds(2.4));
        run.NextSample.ShouldBe(1);
        run.Advance(Start + TimeSpan.FromSeconds(2.5));
        run.NextSample.ShouldBe(2);
        run.Advance(Start + TimeSpan.FromMinutes(1));
        run.NextSample.ShouldBe(25, "48 h of scenario time, samples 0 to 24");
    }

    [Fact]
    public void Advance_TwiceAtTheSameTime_QueuesNothingTheSecondTime()
    {
        var run = new SimulationRun(DemoPatients.All, Options(), Start);
        run.Advance(Start + TimeSpan.FromSeconds(10));

        run.Advance(Start + TimeSpan.FromSeconds(10)).Queued.ShouldBe(0);
        run.Advance(Start - TimeSpan.FromSeconds(1)).Queued.ShouldBe(0, "a clock that went back takes nothing");
    }

    [Fact]
    public void Advance_EffectiveTimes_AreNeverInTheFutureAndFollowTheSamples()
    {
        var run = new SimulationRun(DemoPatients.All, Options(), Start);
        var now = Start + TimeSpan.FromSeconds(95);
        run.Advance(now);

        var readings = Drain(run);

        readings.ShouldNotBeEmpty();
        readings.ShouldAllBe(reading => reading.EffectiveAt >= Start && reading.EffectiveAt <= now);
        readings.Select(reading => reading.EffectiveAt).ShouldBeInOrder(SortDirection.Ascending);
        readings.Select(reading => reading.EffectiveAt).Distinct().Count().ShouldBe((int)run.NextSample, "one effective time per sample");
        run.EffectiveTimeOf(TimeSpan.FromHours(48)).ShouldBe(Start + TimeSpan.FromMinutes(1));
    }

    [Fact]
    public void Advance_AtSpeedOne_PlaysInRealTime()
    {
        var run = new SimulationRun(DemoPatients.All, Options(speedFactor: 1), Start);

        run.Advance(Start + TimeSpan.FromHours(1)).Queued.ShouldBe(ReadingsPerSample, "only sample 0 is due within the first 2 h");
        run.Advance(Start + TimeSpan.FromHours(2)).Queued.ShouldBe(ReadingsPerSample);
        run.EffectiveTimeOf(TimeSpan.FromHours(2)).ShouldBe(Start + TimeSpan.FromHours(2));
    }

    [Fact]
    public void Advance_ReadingsAreThePatientsScenarioReadings()
    {
        var options = Options();
        var run = new SimulationRun(DemoPatients.All, options, Start);
        run.Advance(Start + TimeSpan.FromSeconds(30));

        var readings = Drain(run);

        foreach (var patient in DemoPatients.All)
        {
            var expected = ScenarioGenerator.Generate(patient, options.Seed, options.SampleInterval, 0, run.NextSample)
                .Select(reading => (reading.Vital.Code, reading.Value, reading.Vital.Unit, run.EffectiveTimeOf(reading.Elapsed)));
            readings.Where(reading => reading.CaseId == patient.CaseId)
                .Select(reading => (reading.Code, reading.Value, reading.Unit, reading.EffectiveAt))
                .ShouldBe(expected, patient.PatientRef);
        }
    }

    [Fact]
    public void NextBatch_TakesAtMostMaxBatchSizeWithAFreshKey()
    {
        var run = new SimulationRun(DemoPatients.All, Options(maxBatchSize: 20), Start);
        run.Advance(Start + TimeSpan.FromSeconds(5));
        var waiting = run.Pending;

        var first = run.NextBatch().ShouldNotBeNull();
        first.Readings.Count.ShouldBe(20);
        run.InFlight.ShouldBe(20);
        run.Pending.ShouldBe(waiting - 20);
        run.Complete(first, BatchOutcome.Stored);

        var second = run.NextBatch().ShouldNotBeNull();
        second.IdempotencyKey.ShouldNotBe(first.IdempotencyKey);
        second.Readings.Count.ShouldBe(waiting - 20);
        run.Complete(second, BatchOutcome.Stored);

        run.NextBatch().ShouldBeNull();
        run.InFlight.ShouldBe(0);
    }

    [Fact]
    public void NextBatch_AfterARetry_SendsTheSameBatchWithTheSameKey()
    {
        var run = new SimulationRun(DemoPatients.All, Options(), Start);
        run.Advance(Start);
        var batch = run.NextBatch().ShouldNotBeNull();

        run.Complete(batch, BatchOutcome.Retry);
        run.Advance(Start + TimeSpan.FromSeconds(5));

        var again = run.NextBatch().ShouldNotBeNull();
        again.ShouldBeSameAs(batch);
        again.IdempotencyKey.ShouldBe(batch.IdempotencyKey);
        run.Pending.ShouldBeGreaterThan(0, "newer readings wait behind it");
    }

    [Fact]
    public void Complete_Rejected_DropsTheBatch()
    {
        var run = new SimulationRun(DemoPatients.All, Options(), Start);
        run.Advance(Start);
        var batch = run.NextBatch().ShouldNotBeNull();

        run.Complete(batch, BatchOutcome.Rejected);

        run.InFlight.ShouldBe(0);
        run.NextBatch().ShouldBeNull();
    }

    [Fact]
    public void Complete_ABatchNotInFlight_Throws()
    {
        var run = new SimulationRun(DemoPatients.All, Options(), Start);
        run.Advance(Start);
        run.NextBatch();

        Should.Throw<InvalidOperationException>(() => run.Complete(ReadingBatch.Create([]), BatchOutcome.Stored));
    }

    [Fact]
    public void Advance_WhenTooManyWait_DropsTheOldest()
    {
        var run = new SimulationRun(DemoPatients.All, Options(maxBatchSize: 10, maxPendingReadings: 50), Start);
        run.Advance(Start);
        var inFlight = run.NextBatch().ShouldNotBeNull();
        run.Complete(inFlight, BatchOutcome.Retry);
        var waiting = run.Pending + run.InFlight;

        var (queued, dropped) = run.Advance(Start + TimeSpan.FromSeconds(60));

        queued.ShouldBeGreaterThan(50);
        dropped.ShouldBe(waiting + queued - 50);
        (run.Pending + run.InFlight).ShouldBe(50);
        run.NextBatch().ShouldBeSameAs(inFlight, "the batch in flight is never dropped");
    }

    [Fact]
    public void ReadingBatch_Create_GivesEveryBatchAFreshKey()
    {
        var keys = Enumerable.Range(0, 100).Select(_ => ReadingBatch.Create([]).IdempotencyKey).ToList();

        keys.Distinct().Count().ShouldBe(100);
        keys.ShouldNotContain(Guid.Empty);
    }

    private static DeviceSimulatorOptions Options(double speedFactor = 2880, int maxBatchSize = 500, int maxPendingReadings = 10_000) => new()
    {
        Seed = 73,
        SampleInterval = TimeSpan.FromHours(2),
        SpeedFactor = speedFactor,
        MaxBatchSize = maxBatchSize,
        MaxPendingReadings = maxPendingReadings,
    };

    private static List<DeviceReading> Drain(SimulationRun run)
    {
        var readings = new List<DeviceReading>();
        while (run.NextBatch() is { } batch)
        {
            readings.AddRange(batch.Readings);
            run.Complete(batch, BatchOutcome.Stored);
        }

        return readings;
    }
}
