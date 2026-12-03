using CareBridge.BuildingBlocks.Messaging;
using Monitoring.Api.Infrastructure.Persistence;
using Monitoring.Api.Infrastructure.Telemetry;
using Monitoring.Domain.Observations;

namespace Monitoring.Api.Features.Shared;

/// <summary>
/// Stores recorded observations: the one write path of both <c>POST /api/v1/observations</c> and the batch. The
/// observations and their <c>observation-recorded</c> events are saved in one transaction through the outbox, with one
/// <c>SaveChanges</c> however many observations there are, so a batch is stored whole or not at all.
/// </summary>
/// <remarks>
/// The seam of the rules engine (#70): rule evaluation is not part of ingestion, it runs after it. The hand-off belongs
/// in <see cref="RecordAsync"/>, in the same transaction as the observations, so that a stored observation is always
/// evaluated and an observation that was not stored never is.
/// </remarks>
internal sealed class ObservationIngestion(
    MonitoringDbContext db,
    IIntegrationEventPublisher events,
    IUnitOfWork unitOfWork,
    MonitoringMetrics metrics)
{
    /// <summary>Saves observations and stages their integration events, in one transaction.</summary>
    /// <param name="observations">The observations, just recorded.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the transaction is committed.</returns>
    public async Task RecordAsync(IReadOnlyList<Observation> observations, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(observations);

        db.Observations.AddRange(observations);

        // observation-recorded joins the same transaction through the outbox: committed with the observations, or not at
        // all. #70 hands the observations to rule evaluation here, before the commit.
        await events.PublishAllAsync(
            IntegrationEventMapper.Map(observations.SelectMany(observation => observation.DequeueDomainEvents())),
            cancellationToken);
        await unitOfWork.CommitAsync(cancellationToken);

        metrics.Recorded(observations);
    }
}
