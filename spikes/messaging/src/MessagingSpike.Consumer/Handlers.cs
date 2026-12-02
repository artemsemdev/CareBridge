using System.Collections.Concurrent;
using System.Diagnostics;
using MessagingSpike.Contracts;
using Wolverine;

namespace MessagingSpike.Consumer;

/// <summary>Simulates a downstream dependency that keeps failing (e.g. an SMS gateway outage).</summary>
public sealed class SimulatedDownstreamFailure(string message) : Exception(message);

/// <summary>
/// Records handler attempt timestamps in memory (DB writes of failed attempts roll back), so the
/// spike's tests can observe retries and back-off.
/// </summary>
public sealed class AttemptRecorder(TimeProvider clock)
{
    private readonly ConcurrentDictionary<Guid, ConcurrentQueue<DateTimeOffset>> _attempts = new();

    public void Record(Guid intakeId) => _attempts.GetOrAdd(intakeId, _ => new()).Enqueue(clock.GetUtcNow());

    public IReadOnlyList<DateTimeOffset> For(Guid intakeId) =>
        _attempts.TryGetValue(intakeId, out var q) ? q.ToArray() : [];
}

/// <summary>
/// Wolverine handlers. With AutoApplyTransactions + the durable inbox, Wolverine wraps each call in
/// one transaction that saves the DbContext changes AND marks the inbox envelope as handled.
/// </summary>
public static class IntakeRegisteredHandler
{
    public const string PoisonPrefix = "poison-";

    public static void Handle(IntakeRegistered @event, ConsumerDbContext db, Envelope envelope, AttemptRecorder attempts, TimeProvider clock)
    {
        attempts.Record(@event.IntakeId);

        if (@event.Reference.StartsWith(PoisonPrefix, StringComparison.Ordinal))
        {
            throw new SimulatedDownstreamFailure($"Downstream rejected intake {@event.IntakeId} (attempt {envelope.Attempts}).");
        }

        db.HandledEvents.Add(new HandledEvent
        {
            IntakeId = @event.IntakeId,
            Reference = @event.Reference,
            EventType = nameof(IntakeRegistered),
            MessageId = envelope.Id,
            TraceId = Activity.Current?.TraceId.ToHexString(),
            HandledAt = clock.GetUtcNow(),
        });
    }
}

public static class IntakeFollowUpDueHandler
{
    public static void Handle(IntakeFollowUpDue @event, ConsumerDbContext db, Envelope envelope, TimeProvider clock)
    {
        db.HandledEvents.Add(new HandledEvent
        {
            IntakeId = @event.IntakeId,
            EventType = nameof(IntakeFollowUpDue),
            MessageId = envelope.Id,
            TraceId = Activity.Current?.TraceId.ToHexString(),
            DueAt = @event.DueAt,
            HandledAt = clock.GetUtcNow(),
        });
    }
}
