using System.Diagnostics.Metrics;
using CareBridge.BuildingBlocks.Observability.Metrics;

namespace CareBridge.Shared.Infrastructure.Telemetry;

/// <summary>
/// The metrics of the legacy RabbitMQ event bus (#168, docs/developer/observability.md). The meter is the one the v2
/// messaging building block uses (<c>CareBridge.Messaging</c>), so the legacy dead letters appear next to the v2
/// <c>carebridge.messaging.dead_letters</c> gauge.
/// </summary>
/// <remarks>
/// No tags: each legacy service has one queue, so the resource (<c>service.name</c>) already says where the message
/// failed. The message id and event payload never become tags.
/// </remarks>
public sealed class MessagingMetrics
{
    /// <summary>The messaging meter, shared with the v2 messaging building block.</summary>
    public const string MeterName = "CareBridge.Messaging";

    /// <summary>Messages moved to a dead-letter queue after their last failed attempt.</summary>
    public const string DeadLettered = "carebridge.messaging.dead_lettered";

    private readonly Counter<long> _deadLettered;

    public MessagingMetrics(IMeterFactory meterFactory)
    {
        ArgumentNullException.ThrowIfNull(meterFactory);

        var meter = meterFactory.CreateCareBridgeMeter(MeterName);
        _deadLettered = meter.CreateCareBridgeCounter(
            DeadLettered, "{message}", "Messages moved to a dead-letter queue after their last failed attempt.");
    }

    public void MessageDeadLettered() => _deadLettered.Add(1);
}
