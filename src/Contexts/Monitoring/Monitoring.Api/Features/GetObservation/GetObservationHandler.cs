using Microsoft.EntityFrameworkCore;
using Monitoring.Api.Features.Shared;
using Monitoring.Api.Infrastructure.Persistence;

namespace Monitoring.Api.Features.GetObservation;

/// <summary>Loads an observation, or returns <see langword="null"/> when it does not exist.</summary>
internal sealed class GetObservationHandler(MonitoringDbContext db)
{
    public async Task<ObservationResponse?> HandleAsync(Guid id, CancellationToken cancellationToken)
    {
        var observation = await db.Observations.AsNoTracking().SingleOrDefaultAsync(observation => observation.Id == id, cancellationToken);
        return observation is null ? null : ObservationResponse.From(observation);
    }
}
