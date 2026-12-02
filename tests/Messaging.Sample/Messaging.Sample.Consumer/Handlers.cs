using System.Collections.Concurrent;
using System.Diagnostics;
using CareBridge.BuildingBlocks.Contracts;
using CareBridge.BuildingBlocks.Messaging;
using Messaging.Sample.Contracts;
using Wolverine;

namespace Messaging.Sample.Consumer;

/// <summary>Simulates a downstream dependency that keeps failing, such as an SMS gateway outage: a transient failure.</summary>
public sealed class SimulatedDownstreamException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="SimulatedDownstreamException"/> class.</summary>
    public SimulatedDownstreamException()
    {
    }

    /// <summary>Initializes a new instance of the <see cref="SimulatedDownstreamException"/> class.</summary>
    /// <param name="message">The message.</param>
    public SimulatedDownstreamException(string message)
        : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="SimulatedDownstreamException"/> class.</summary>
    /// <param name="message">The message.</param>
    /// <param name="innerException">The inner exception.</param>
    public SimulatedDownstreamException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Records handler attempts in memory (the database writes of failed attempts roll back), so tests can observe retries
/// and their back-off.
/// </summary>
/// <param name="clock">The clock.</param>
public sealed class AttemptRecorder(TimeProvider clock)
{
    private readonly ConcurrentDictionary<Guid, ConcurrentQueue<DateTimeOffset>> _attempts = new();

    /// <summary>Records an attempt for an intake.</summary>
    /// <param name="intakeId">The intake.</param>
    public void Record(Guid intakeId) => _attempts.GetOrAdd(intakeId, _ => new()).Enqueue(clock.GetUtcNow());

    /// <summary>Gets the attempts for an intake, oldest first.</summary>
    /// <param name="intakeId">The intake.</param>
    /// <returns>The attempt times.</returns>
    public IReadOnlyList<DateTimeOffset> For(Guid intakeId) =>
        _attempts.TryGetValue(intakeId, out var attempts) ? [.. attempts] : [];
}

/// <summary>
/// Handles <see cref="IntakeRegistered"/>. With the durable inbox and the transactional middleware, Wolverine runs each
/// call in one transaction that saves the <see cref="ConsumerDbContext"/> changes and marks the inbox envelope handled.
/// </summary>
public static class IntakeRegisteredHandler
{
    /// <summary>References starting with this fail transiently on every attempt: retried, then dead-lettered.</summary>
    public const string PoisonPrefix = "poison-";

    /// <summary>References starting with this fail non-transiently: dead-lettered without retries.</summary>
    public const string InvalidPrefix = "invalid-";

    /// <summary>Handles the event.</summary>
    /// <param name="message">The event.</param>
    /// <param name="db">The consumer's context, in the handler's transaction.</param>
    /// <param name="envelope">The Wolverine envelope (only read for the message id, for the tests).</param>
    /// <param name="attempts">The attempt recorder.</param>
    /// <param name="clock">The clock.</param>
    public static void Handle(IntakeRegistered message, ConsumerDbContext db, Envelope envelope, AttemptRecorder attempts, TimeProvider clock)
    {
        attempts.Record(message.IntakeId);

        if (message.ReferenceCode.StartsWith(PoisonPrefix, StringComparison.Ordinal))
        {
            throw new SimulatedDownstreamException($"The downstream system rejected intake {message.IntakeId} (attempt {envelope.Attempts}).");
        }

        if (message.ReferenceCode.StartsWith(InvalidPrefix, StringComparison.Ordinal))
        {
            throw new NonTransientMessageException($"Intake {message.IntakeId} can never be processed.");
        }

        db.HandledEvents.Add(new HandledEvent
        {
            IntakeId = message.IntakeId,
            ReferenceCode = message.ReferenceCode,
            MessageType = IntegrationEventDescriptor.For<IntakeRegistered>().MessageTypeName,
            MessageId = envelope.Id,
            TraceId = Activity.Current?.TraceId.ToHexString(),
            HandledAt = clock.GetUtcNow(),
        });
    }
}

/// <summary>Handles <see cref="IntakeFollowUpDue"/>.</summary>
public static class IntakeFollowUpDueHandler
{
    /// <summary>Handles the event.</summary>
    /// <param name="message">The event.</param>
    /// <param name="db">The consumer's context, in the handler's transaction.</param>
    /// <param name="envelope">The Wolverine envelope.</param>
    /// <param name="clock">The clock.</param>
    public static void Handle(IntakeFollowUpDue message, ConsumerDbContext db, Envelope envelope, TimeProvider clock)
    {
        db.HandledEvents.Add(new HandledEvent
        {
            IntakeId = message.IntakeId,
            MessageType = IntegrationEventDescriptor.For<IntakeFollowUpDue>().MessageTypeName,
            MessageId = envelope.Id,
            TraceId = Activity.Current?.TraceId.ToHexString(),
            DueAt = message.DueAt,
            HandledAt = clock.GetUtcNow(),
        });
    }
}
