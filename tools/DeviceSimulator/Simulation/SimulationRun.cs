using CareBridge.DeviceSimulator.Monitoring;
using CareBridge.DeviceSimulator.Scenarios;

namespace CareBridge.DeviceSimulator.Simulation;

/// <summary>
/// The state of one run of the simulator, without I/O: which samples are due, the readings waiting to be sent and the
/// batch being sent. Scenario time runs <see cref="DeviceSimulatorOptions.SpeedFactor"/> times faster than the clock from
/// the moment the run started; a sample <c>n</c> falls due when <c>n × SampleInterval</c> of scenario time has passed, and
/// its readings are taken at that moment of real time (<c>start + n × SampleInterval / SpeedFactor</c>), so effective
/// times are never in the future and are as far apart as the speed allows. At <c>SpeedFactor</c> 1 a reading arrives
/// exactly when a real device would send it.
/// </summary>
/// <param name="patients">The simulated patients.</param>
/// <param name="options">The simulator's settings.</param>
/// <param name="startedAt">When the run started.</param>
internal sealed class SimulationRun(IReadOnlyList<SimulatedPatient> patients, DeviceSimulatorOptions options, DateTimeOffset startedAt)
{
    private readonly Queue<DeviceReading> _pending = new();
    private ReadingBatch? _inFlight;

    /// <summary>Gets when the run started.</summary>
    public DateTimeOffset StartedAt => startedAt;

    /// <summary>Gets the number of the next sample to take.</summary>
    public long NextSample { get; private set; }

    /// <summary>Gets the readings waiting to be sent, not counting the batch in flight.</summary>
    public int Pending => _pending.Count;

    /// <summary>Gets the readings in the batch being sent, which a failed send keeps for the next try.</summary>
    public int InFlight => _inFlight?.Readings.Count ?? 0;

    /// <summary>
    /// Takes every sample that has fallen due by <paramref name="now"/> and queues its readings. When more than
    /// <see cref="DeviceSimulatorOptions.MaxPendingReadings"/> wait, the oldest are dropped.
    /// </summary>
    /// <param name="now">The current time.</param>
    /// <returns>How many readings were queued and how many old ones were dropped.</returns>
    public (int Queued, int Dropped) Advance(DateTimeOffset now)
    {
        var elapsed = now - startedAt;
        if (elapsed < TimeSpan.Zero)
        {
            return (0, 0);
        }

        var scenarioTime = elapsed * options.SpeedFactor;
        var lastDue = (long)Math.Floor(scenarioTime / options.SampleInterval);
        var queued = 0;
        for (var sample = NextSample; sample <= lastDue; sample++)
        {
            foreach (var patient in patients)
            {
                foreach (var reading in ScenarioGenerator.Generate(patient, options.Seed, options.SampleInterval, sample, sample + 1))
                {
                    _pending.Enqueue(new DeviceReading(
                        patient.CaseId,
                        reading.Vital.Code,
                        reading.Value,
                        reading.Vital.Unit,
                        EffectiveTimeOf(reading.Elapsed)));
                    queued++;
                }
            }
        }

        NextSample = Math.Max(NextSample, lastDue + 1);

        var dropped = 0;
        while (_pending.Count + InFlight > options.MaxPendingReadings && _pending.Count > 0)
        {
            _pending.Dequeue();
            dropped++;
        }

        return (queued, dropped);
    }

    /// <summary>
    /// Gets the batch to send: the one in flight again (same readings, same key) if its last send failed, otherwise a new
    /// batch with a fresh key of up to <see cref="DeviceSimulatorOptions.MaxBatchSize"/> waiting readings, oldest first.
    /// </summary>
    /// <returns>The batch, or <see langword="null"/> when nothing waits.</returns>
    public ReadingBatch? NextBatch()
    {
        if (_inFlight is null && _pending.Count > 0)
        {
            var readings = new List<DeviceReading>(Math.Min(_pending.Count, options.MaxBatchSize));
            while (readings.Count < options.MaxBatchSize && _pending.TryDequeue(out var reading))
            {
                readings.Add(reading);
            }

            _inFlight = ReadingBatch.Create(readings);
        }

        return _inFlight;
    }

    /// <summary>Records what became of the batch in flight: stored or refused for good drops it, a retry keeps it.</summary>
    /// <param name="batch">The batch that was sent.</param>
    /// <param name="outcome">What became of it.</param>
    public void Complete(ReadingBatch batch, BatchOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(batch);
        if (!ReferenceEquals(batch, _inFlight))
        {
            throw new InvalidOperationException("Only the batch in flight can be completed.");
        }

        if (outcome != BatchOutcome.Retry)
        {
            _inFlight = null;
        }
    }

    /// <summary>Gets the real time at which a reading taken <paramref name="elapsed"/> of scenario time into the run is due.</summary>
    /// <param name="elapsed">The scenario time since the start.</param>
    /// <returns>The effective time of the reading.</returns>
    public DateTimeOffset EffectiveTimeOf(TimeSpan elapsed) => startedAt + (elapsed / options.SpeedFactor);
}
