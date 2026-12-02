using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace CareBridge.BuildingBlocks.Messaging.DeadLetters;

/// <summary>
/// Reports the latest dead-letter count: <c>Degraded</c> while any dead letter exists, <c>Healthy</c> otherwise. A
/// degraded readiness probe still answers HTTP 200, so dead letters never take a replica out of rotation; the status
/// and the counts are there for operators and alerts.
/// </summary>
/// <param name="state">The latest count from the <c>DeadLetterMonitor</c>.</param>
public sealed class DeadLetterHealthCheck(DeadLetterState state) : IHealthCheck
{
    /// <summary>The registration name of the check.</summary>
    public const string Name = "messaging-dead-letters";

    /// <inheritdoc />
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        if (state.Latest is not { } counts)
        {
            return Task.FromResult(HealthCheckResult.Healthy("Dead letters have not been counted yet."));
        }

        var data = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            [MessagingTelemetry.WolverineStore] = counts.Wolverine,
            ["counted_at"] = counts.CountedAt,
        };
        foreach (var (subscription, count) in counts.ServiceBus)
        {
            data[$"{MessagingTelemetry.ServiceBusStore}:{subscription}"] = count;
        }

        return Task.FromResult(counts.Total == 0
            ? HealthCheckResult.Healthy("No dead letters.", data)
            : HealthCheckResult.Degraded($"{counts.Total} dead letter(s) waiting to be replayed or discarded.", data: data));
    }
}
