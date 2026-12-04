using System.Diagnostics;
using CareBridge.BuildingBlocks.Contracts;
using Insights.Api.Infrastructure.Persistence;
using Insights.Api.Infrastructure.Projections;
using Insights.Api.Infrastructure.Telemetry;
using Insights.Domain.Events;
using Insights.Domain.Projections;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Insights.Api.Features.ProjectEvents;

/// <summary>
/// Projects one consumed event, in one transaction: takes the <see cref="ProjectionGate"/> shared, archives the event by
/// its id (<see cref="EventArchive"/>), and, when it is new, merges its <see cref="ProjectionChanges"/> into the projection
/// rows (<see cref="ProjectionWriter"/>). The archive row and the projection rows commit together, or neither does.
/// </summary>
/// <remarks>
/// The event id is the CloudEvents id, which travels as the Service Bus message id: Wolverine's durable inbox already
/// discards a redelivery of it, and the archive discards a copy that reaches the handler anyway (a replay from the
/// dead-letter queue after the inbox's retention, or two copies handled at once).
/// </remarks>
/// <param name="clock">The clock, at the database's precision.</param>
/// <param name="metrics">The context's metrics.</param>
/// <param name="logger">The logger.</param>
public sealed partial class EventProjector(TimeProvider clock, InsightsMetrics metrics, ILogger<EventProjector> logger)
{
    /// <summary>Archives and projects an event, unless it was archived before.</summary>
    /// <param name="db">The context; in the handler's transaction when there is one, otherwise in one of its own.</param>
    /// <param name="eventId">The event's id.</param>
    /// <param name="integrationEvent">The event.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns><see langword="true"/> when the event was new and projected.</returns>
    public async Task<bool> ProjectAsync(InsightsDbContext db, Guid eventId, object integrationEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(integrationEvent);

        var descriptor = IntegrationEventDescriptor.For(integrationEvent.GetType());
        using var activity = InsightsTelemetry.ActivitySource.StartActivity("ProjectEvent");
        activity?.SetTag(InsightsTelemetry.EventIdAttribute, eventId);
        activity?.SetTag(InsightsTelemetry.EventTypeAttribute, descriptor.Type);

        var archived = new ArchivedEvent(eventId, ContractMapper.ToDomain(integrationEvent));
        var category = Projector.CategoryOf(archived.Event);

        // Wolverine's EF Core middleware opens the transaction before the handler runs; a direct caller (a test) gets one
        // here, so the archive row and the projection rows always commit together.
        await using var owned = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(cancellationToken) : null;

        await ProjectionGate.EnterSharedAsync(db.Database, cancellationToken);
        var isNew = await EventArchive.TryAppendAsync(db.Database, archived, integrationEvent, clock.GetUtcNow(), cancellationToken);
        if (isNew)
        {
            await ProjectionWriter.ApplyAsync(db, Projector.Project(archived), cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
        }

        if (owned is not null)
        {
            await owned.CommitAsync(cancellationToken);
        }

        activity?.SetTag(InsightsTelemetry.DuplicateAttribute, !isNew);
        if (isNew)
        {
            metrics.Projected(category);
            LogProjected(logger, descriptor.Type, eventId, archived.CaseId);
        }
        else
        {
            metrics.Skipped(category);
            LogSkipped(logger, descriptor.Type, eventId);
        }

        return isNew;
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Projected {EventType} {EventId} of case {CaseId}.")]
    private static partial void LogProjected(ILogger logger, string eventType, Guid eventId, Guid? caseId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Skipped {EventType} {EventId}: archived already.")]
    private static partial void LogSkipped(ILogger logger, string eventType, Guid eventId);
}
