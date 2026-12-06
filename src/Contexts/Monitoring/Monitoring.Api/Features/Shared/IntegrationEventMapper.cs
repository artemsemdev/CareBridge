using System.Diagnostics;
using CareBridge.BuildingBlocks.Contracts;
using CareBridge.BuildingBlocks.Messaging;
using Monitoring.Domain.Alerts;
using Monitoring.Domain.Common;
using Monitoring.Domain.Observations;
using Monitoring.Domain.Rules;
using Published = Monitoring.Contracts;

namespace Monitoring.Api.Features.Shared;

/// <summary>
/// Maps the aggregates' domain events to the context's integration events (Monitoring.Contracts). Domain events are
/// in-process facts; integration events are the contract other contexts consume, PHI-minimized
/// (docs/architecture/event-contract-policy.md, section 4). <see cref="ObservationIngestion"/> dequeues the domain events
/// before the commit, maps them here and stages the result with <see cref="IIntegrationEventPublisher"/>, so the events
/// and the observations are saved in one transaction.
/// </summary>
/// <remarks>
/// <see cref="ObservationRecorded"/> becomes <see cref="Published.ObservationRecorded"/> without the value and the unit:
/// the reading stays in monitoring. The alert events (<see cref="MapAlert"/>) carry the alert's identity, type, severity,
/// rule and milestone, the lifecycle's instants and, on <c>alert-raised</c>, the raising reading's effective time; never
/// its title, description, evidence, resolution note or the user.
/// </remarks>
internal static class IntegrationEventMapper
{
    /// <summary>Maps domain events, in order, to the integration events they publish.</summary>
    /// <param name="domainEvents">The dequeued domain events.</param>
    /// <returns>The integration events, in the order of the domain events.</returns>
    public static IReadOnlyList<IIntegrationEvent> Map(IEnumerable<IDomainEvent> domainEvents)
    {
        ArgumentNullException.ThrowIfNull(domainEvents);

        return
        [
            .. domainEvents.Select(domainEvent => domainEvent switch
            {
                ObservationRecorded recorded => new Published.ObservationRecorded(
                    recorded.ObservationId, recorded.CaseId, recorded.ObservationCode, recorded.EffectiveAt, recorded.OccurredAt),
                _ => throw new UnreachableException($"The domain event {domainEvent.GetType().Name} has no integration event mapping."),
            }),
        ];
    }

    /// <summary>Maps an alert's domain events, in order, to the integration events they publish.</summary>
    /// <param name="alert">The alert, after the changes that recorded the events.</param>
    /// <param name="domainEvents">The alert's dequeued domain events.</param>
    /// <returns>The integration events, in the order of the domain events.</returns>
    public static IReadOnlyList<IIntegrationEvent> MapAlert(Alert alert, IEnumerable<IDomainEvent> domainEvents)
    {
        ArgumentNullException.ThrowIfNull(alert);
        ArgumentNullException.ThrowIfNull(domainEvents);

        var type = ToContract(alert.Type);
        var severity = ToContract(alert.Severity);
        return
        [
            .. domainEvents.Select(domainEvent => domainEvent switch
            {
                AlertRaised raised => (IIntegrationEvent)new Published.AlertRaised(
                    alert.Id,
                    alert.CaseId,
                    type,
                    severity,
                    raised.OccurredAt,
                    alert.RuleId,
                    alert.RuleVersion,
                    alert.ObservationId,
                    alert.MilestoneId,
                    alert.EffectiveAt),
                AlertAcknowledged acknowledged => new Published.AlertAcknowledged(
                    alert.Id, alert.CaseId, type, severity, alert.RaisedAt, acknowledged.OccurredAt, alert.RuleId, alert.MilestoneId, alert.EscalatedAt),
                AlertResolved resolved => new Published.AlertResolved(
                    alert.Id, alert.CaseId, type, severity, alert.RaisedAt, resolved.OccurredAt, alert.RuleId, alert.MilestoneId, alert.AcknowledgedAt, alert.EscalatedAt),
                AlertEscalated escalated => new Published.AlertEscalated(
                    alert.Id, alert.CaseId, type, severity, alert.RaisedAt, escalated.OccurredAt, alert.RuleId, alert.MilestoneId),
                _ => throw new UnreachableException($"The domain event {domainEvent.GetType().Name} has no integration event mapping."),
            }),
        ];
    }

    /// <summary>Maps an alert type to its contract copy.</summary>
    /// <param name="type">The domain's alert type.</param>
    /// <returns>The contract's alert type.</returns>
    public static Published.AlertType ToContract(AlertType type) => type switch
    {
        AlertType.Threshold => Published.AlertType.Threshold,
        AlertType.Trend => Published.AlertType.Trend,
        AlertType.MissedMilestone => Published.AlertType.MissedMilestone,
        _ => throw new UnreachableException($"The alert type {type} has no contract value."),
    };

    /// <summary>Maps a severity to its contract copy.</summary>
    /// <param name="severity">The domain's severity.</param>
    /// <returns>The contract's severity.</returns>
    public static Published.AlertSeverity ToContract(Severity severity) => severity switch
    {
        Severity.Low => Published.AlertSeverity.Low,
        Severity.Medium => Published.AlertSeverity.Medium,
        Severity.High => Published.AlertSeverity.High,
        Severity.Critical => Published.AlertSeverity.Critical,
        _ => throw new UnreachableException($"The severity {severity} has no contract value."),
    };

    /// <summary>Stages integration events in the outbox of the current unit of work, in order.</summary>
    /// <param name="publisher">The publisher.</param>
    /// <param name="integrationEvents">The events.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when every event is staged.</returns>
    public static async Task PublishAllAsync(
        this IIntegrationEventPublisher publisher,
        IEnumerable<IIntegrationEvent> integrationEvents,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(publisher);
        ArgumentNullException.ThrowIfNull(integrationEvents);

        // Wolverine routes by the runtime type, so each event goes to its own topic.
        foreach (var integrationEvent in integrationEvents)
        {
            await publisher.PublishAsync(integrationEvent, cancellationToken);
        }
    }
}
