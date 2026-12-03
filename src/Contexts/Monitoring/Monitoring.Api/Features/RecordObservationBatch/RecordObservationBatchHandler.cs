using Monitoring.Api.Features.Shared;
using Monitoring.Api.Infrastructure.Telemetry;
using Monitoring.Domain.Common;
using Monitoring.Domain.Observations;

namespace Monitoring.Api.Features.RecordObservationBatch;

/// <summary>The outcome of a batch: every reading recorded, or the item that refused the batch.</summary>
internal union BatchOutcome(RecordedBatch, RejectedBatchItem);

/// <summary>A batch that was stored whole.</summary>
/// <param name="Observations">The observations, in the order of the request's items.</param>
internal sealed record RecordedBatch(IReadOnlyList<Observation> Observations);

/// <summary>The first item of a batch that the domain refused; nothing of the batch was stored.</summary>
/// <param name="Index">The item's position in the request, from 0.</param>
/// <param name="Error">Why it was refused.</param>
internal sealed record RejectedBatchItem(int Index, DomainError Error);

/// <summary>
/// Records a batch, all or nothing: every item becomes an observation, then <see cref="ObservationIngestion"/> stores them
/// with their events in one transaction and one <c>SaveChanges</c>. Validation already refused a batch with an invalid
/// item, with every problem; an item refused here (the clock moved it out of its window since) refuses the whole batch.
/// </summary>
internal sealed class RecordObservationBatchHandler(ObservationIngestion ingestion, TimeProvider timeProvider)
{
    public async Task<BatchOutcome> HandleAsync(RecordObservationBatchRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var activity = MonitoringTelemetry.ActivitySource.StartActivity("RecordObservationBatch");

        // One time for the whole batch: every observation is recorded at the same instant.
        var now = timeProvider.GetUtcNow();
        var items = request.Items ?? [];
        var observations = new List<Observation>(items.Count);
        for (var index = 0; index < items.Count; index++)
        {
            var recorded = items[index].ToObservation(now);
            if (recorded.Value is not Observation observation)
            {
                return new RejectedBatchItem(index, recorded.Error!);
            }

            observations.Add(observation);
        }

        activity?.SetTag(MonitoringTelemetry.ObservationCountAttribute, observations.Count);

        await ingestion.RecordAsync(observations, cancellationToken);
        return new RecordedBatch(observations);
    }
}
