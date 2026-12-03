using Monitoring.Api.Features.Shared;
using Monitoring.Api.Infrastructure.Telemetry;
using Monitoring.Domain.Common;
using Monitoring.Domain.Observations;

namespace Monitoring.Api.Features.RecordObservation;

/// <summary>
/// Records one reading and stores it with its <c>observation-recorded</c> event through
/// <see cref="ObservationIngestion"/>. The case is not looked up: monitoring has no copy of the caseload until the
/// projection of active cases (#71), so a reading for a case that does not exist is stored like any other.
/// </summary>
internal sealed class RecordObservationHandler(ObservationIngestion ingestion, TimeProvider timeProvider)
{
    public async Task<Result<Observation>> HandleAsync(RecordObservationRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var activity = MonitoringTelemetry.ActivitySource.StartActivity("RecordObservation");

        var recorded = request.ToObservation(timeProvider.GetUtcNow());
        if (recorded.Value is not Observation observation)
        {
            return recorded.Error!;
        }

        activity?.SetTag(MonitoringTelemetry.CaseIdAttribute, observation.CaseId);
        activity?.SetTag(MonitoringTelemetry.ObservationIdAttribute, observation.Id);

        await ingestion.RecordAsync([observation], cancellationToken);
        return observation;
    }
}
