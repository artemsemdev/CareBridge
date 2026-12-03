using CareBridge.DeviceSimulator.Monitoring;
using CareBridge.DeviceSimulator.Scenarios;
using Microsoft.Extensions.Options;

namespace CareBridge.DeviceSimulator.Simulation;

/// <summary>
/// Plays the scenarios of <see cref="DemoPatients"/> for as long as the simulator runs: every
/// <see cref="DeviceSimulatorOptions.BatchInterval"/> it takes the samples that fell due (<see cref="SimulationRun"/>) and
/// sends the waiting readings in batches. A batch that failed for a passing reason stays in flight and is sent again, with
/// the same <c>Idempotency-Key</c>, on the next tick; nothing newer is sent before it, so readings arrive in order. No
/// failure stops the worker: monitoring or the identity provider being down only delays the readings.
/// </summary>
/// <param name="scopes">Creates a scope per tick for the typed <see cref="MonitoringClient"/>.</param>
/// <param name="options">The simulator's settings.</param>
/// <param name="timeProvider">The clock.</param>
/// <param name="metrics">The simulator's metrics.</param>
/// <param name="logger">The logger.</param>
internal sealed partial class SimulationWorker(
    IServiceScopeFactory scopes,
    IOptions<DeviceSimulatorOptions> options,
    TimeProvider timeProvider,
    DeviceSimulatorMetrics metrics,
    ILogger<SimulationWorker> logger) : BackgroundService
{
    /// <summary>Runs one tick: take the due samples, then send until nothing waits or a send fails.</summary>
    /// <param name="run">The run.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the tick is done.</returns>
    internal async Task TickAsync(SimulationRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);

        var (_, dropped) = run.Advance(timeProvider.GetUtcNow());
        if (dropped > 0)
        {
            metrics.Dropped(dropped);
            LogDropped(dropped, options.Value.MaxPendingReadings);
        }

        using var scope = scopes.CreateScope();
        var monitoring = scope.ServiceProvider.GetRequiredService<MonitoringClient>();
        while (run.NextBatch() is { } batch)
        {
            var result = await monitoring.RecordBatchAsync(batch, cancellationToken);
            run.Complete(batch, result.Outcome);
            metrics.Sent(batch.Readings.Count, result.Outcome);

            switch (result.Outcome)
            {
                case BatchOutcome.Stored:
                    LogStored(batch.Readings.Count, batch.IdempotencyKey, run.Pending);
                    break;
                case BatchOutcome.Retry:
                    LogRetry(batch.Readings.Count, batch.IdempotencyKey, (int?)result.Status, result.Detail);
                    return;
                default:
                    LogRejected(batch.Readings.Count, batch.IdempotencyKey, (int?)result.Status, result.Detail);
                    break;
            }
        }
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        var run = new SimulationRun(DemoPatients.All, settings, timeProvider.GetUtcNow());
        LogStarted(DemoPatients.All.Count, settings.Seed, settings.SampleInterval, settings.SpeedFactor, settings.MonitoringBaseAddress);
        foreach (var patient in DemoPatients.All)
        {
            LogPatient(patient.PatientRef, patient.CaseId, patient.Scenario.Name);
        }

        using var timer = new PeriodicTimer(settings.BatchInterval, timeProvider);
        do
        {
            try
            {
                await TickAsync(run, stoppingToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                // A bug or an unexpected answer must not stop the feed; the next tick tries again.
                LogTickFailed(exception);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Simulating {Patients} patients (seed {Seed}, a sample every {SampleInterval} of scenario time, {SpeedFactor}x real time), sending to {Monitoring}")]
    private partial void LogStarted(int patients, int seed, TimeSpan sampleInterval, double speedFactor, Uri monitoring);

    [LoggerMessage(Level = LogLevel.Information, Message = "Patient {PatientRef}, case {CaseId}: scenario {Scenario}")]
    private partial void LogPatient(string patientRef, Guid caseId, string scenario);

    [LoggerMessage(Level = LogLevel.Information, Message = "Stored a batch of {Readings} readings (Idempotency-Key {IdempotencyKey}); {Pending} waiting")]
    private partial void LogStored(int readings, Guid idempotencyKey, int pending);

    [LoggerMessage(Level = LogLevel.Warning, Message = "A batch of {Readings} readings was not stored (Idempotency-Key {IdempotencyKey}, status {Status}); it is sent again on the next tick: {Detail}")]
    private partial void LogRetry(int readings, Guid idempotencyKey, int? status, string? detail);

    [LoggerMessage(Level = LogLevel.Error, Message = "Monitoring refused a batch of {Readings} readings (Idempotency-Key {IdempotencyKey}, status {Status}); it is dropped: {Detail}")]
    private partial void LogRejected(int readings, Guid idempotencyKey, int? status, string? detail);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Dropped the {Readings} oldest waiting readings: more than {Limit} were waiting for monitoring")]
    private partial void LogDropped(int readings, int limit);

    [LoggerMessage(Level = LogLevel.Error, Message = "A tick of the simulation failed; the next one tries again")]
    private partial void LogTickFailed(Exception exception);
}
