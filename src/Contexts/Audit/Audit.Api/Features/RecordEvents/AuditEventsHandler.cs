using System.Diagnostics;
using Audit.Api.Infrastructure.Persistence;
using Audit.Api.Infrastructure.Telemetry;
using Audit.Domain.Common;
using Audit.Domain.Records;
using CareBridge.BuildingBlocks.Contracts;
using CareBridge.BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Wolverine;
using Wolverine.ErrorHandling;
using Wolverine.Runtime.Handlers;

namespace Audit.Api.Features.RecordEvents;

/// <summary>
/// The audit consumer: one handler for every integration event (the audit subscription of every topic, see
/// <see cref="AuditedEvents"/>). It reads the event's audit entry and appends it to the hash chain, in one transaction
/// with the durable inbox, so a record and the handled message commit together.
/// </summary>
/// <remarks>
/// <para>
/// <b>Exactly one record per event.</b> The durable inbox discards a redelivery of the same message id; the appender
/// skips an event id that is already in the log; the unique index on the event id rejects anything that slips past both.
/// </para>
/// <para>
/// <b>Refused events.</b> An event the log cannot hold (an empty id, a payload without the aggregate it is about) breaks
/// the producer's contract and can never succeed: it is dead-lettered at once (<see cref="NonTransientMessageException"/>),
/// where the dead-letter monitor counts it. Nothing is ever dropped silently.
/// </para>
/// <para>
/// A Wolverine message handler. It is public, like every type in its signature, because Wolverine compiles the code that
/// calls it into another assembly.
/// </para>
/// </remarks>
public sealed partial class AuditEventsHandler
{
    /// <summary>The cooldowns of an append that lost a race for a sequence number or an event id: short, because the winner has committed.</summary>
    public static readonly TimeSpan[] LostRaceRetryDelays =
    [
        TimeSpan.FromMilliseconds(50),
        TimeSpan.FromMilliseconds(100),
        TimeSpan.FromMilliseconds(250),
    ];

    /// <summary>
    /// Wolverine calls this when it builds the handler chain: a unique violation (a lost race, which the chain's lock
    /// prevents) is retried sooner than other failures, then dead-lettered. Other failures follow the messaging building
    /// block's policy.
    /// </summary>
    /// <param name="chain">The handler chain.</param>
    public static void Configure(HandlerChain chain)
    {
        ArgumentNullException.ThrowIfNull(chain);

        chain.OnException<DbUpdateException>(exception => exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            .RetryWithCooldown(LostRaceRetryDelays)
            .Then.MoveToErrorQueue();
    }

    /// <summary>Audits an integration event.</summary>
    /// <param name="message">The event, of any audited type.</param>
    /// <param name="envelope">Its envelope: the event id, time and trace.</param>
    /// <param name="db">The context, in the handler's transaction.</param>
    /// <param name="appender">Appends to the chain.</param>
    /// <param name="metrics">The context's metrics.</param>
    /// <param name="clock">The clock, at the database's precision.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the record is added to the transaction.</returns>
    public static async Task HandleAsync(
        IIntegrationEvent message,
        Envelope envelope,
        AuditDbContext db,
        AuditAppender appender,
        AuditMetrics metrics,
        TimeProvider clock,
        ILogger<AuditEventsHandler> logger,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(appender);
        ArgumentNullException.ThrowIfNull(metrics);

        var metadata = AuditedMessage.From(envelope, clock);
        var type = IntegrationEventDescriptor.For(message.GetType()).Type;
        using var activity = AuditTelemetry.ActivitySource.StartActivity("AuditEvent");
        activity?.SetTag(AuditTelemetry.EventIdAttribute, metadata.EventId);
        activity?.SetTag(AuditTelemetry.EventTypeAttribute, type);

        var entry = AuditAppender.Read(message, metadata) switch
        {
            AuditEntry read => read,
            DomainError error => throw Refused(activity, type, metadata.EventId, error),
        };

        var outcome = await appender.AppendAsync(db, entry, cancellationToken);
        if (outcome.Record is { } record)
        {
            activity?.SetTag(AuditTelemetry.SequenceAttribute, record.Sequence);
            metrics.RecordAppended();
            LogAppended(logger, record.Sequence, type, metadata.EventId);
        }
        else
        {
            LogDuplicate(logger, type, metadata.EventId);
        }
    }

    private static NonTransientMessageException Refused(Activity? activity, string type, Guid eventId, DomainError error)
    {
        var reason = error is DomainError.ValidationFailed refused ? $"{refused.Field}: {refused.Problem}" : error.GetType().Name;
        activity?.SetStatus(ActivityStatusCode.Error, reason);
        return new NonTransientMessageException($"{type} {eventId} cannot be audited ({reason})");
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Audited {EventType} {EventId} as record {Sequence}.")]
    private static partial void LogAppended(ILogger logger, long sequence, string eventType, Guid eventId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "{EventType} {EventId} is audited already; nothing appended.")]
    private static partial void LogDuplicate(ILogger logger, string eventType, Guid eventId);
}
