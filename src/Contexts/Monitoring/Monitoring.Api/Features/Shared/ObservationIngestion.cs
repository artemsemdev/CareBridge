using CareBridge.BuildingBlocks.Messaging;
using Monitoring.Api.Features.EvaluateRules;
using Monitoring.Api.Infrastructure.Persistence;
using Monitoring.Api.Infrastructure.Telemetry;
using Monitoring.Domain.Observations;

namespace Monitoring.Api.Features.Shared;

/// <summary>
/// Stores recorded observations: the one write path of both <c>POST /api/v1/observations</c> and the batch. The
/// observations, their <c>observation-recorded</c> events and the command that evaluates them against the rules are
/// saved in one transaction through the outbox, with one <c>SaveChanges</c> however many observations there are, so a
/// batch is stored whole or not at all.
/// </summary>
/// <remarks>
/// Rule evaluation (#70) is not part of ingestion: <see cref="RecordAsync"/> only stages one
/// <see cref="EvaluateObservationRules"/> for the whole request on the durable local queue (<see cref="RuleEvaluationQueue"/>),
/// in the same transaction as the observations, so a stored observation is always evaluated, one that was not stored never
/// is, and the request answers without waiting for the rules (ADR-014).
/// </remarks>
internal sealed class ObservationIngestion(
    MonitoringDbContext db,
    IIntegrationEventPublisher events,
    RuleEvaluationQueue evaluation,
    IUnitOfWork unitOfWork,
    MonitoringMetrics metrics)
{
    /// <summary>Saves observations, stages their integration events and their rule evaluation, in one transaction.</summary>
    /// <param name="observations">The observations, just recorded.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the transaction is committed.</returns>
    public async Task RecordAsync(IReadOnlyList<Observation> observations, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(observations);

        db.Observations.AddRange(observations);

        // observation-recorded and the evaluation command join the same transaction through the outbox: committed with
        // the observations, or not at all.
        await events.PublishAllAsync(
            IntegrationEventMapper.Map(observations.SelectMany(observation => observation.DequeueDomainEvents())),
            cancellationToken);
        await evaluation.EnqueueAsync(observations, cancellationToken);
        await unitOfWork.CommitAsync(cancellationToken);

        metrics.Recorded(observations);
    }
}
