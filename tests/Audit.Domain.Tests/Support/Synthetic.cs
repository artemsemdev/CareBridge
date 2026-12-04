using Audit.Domain.Chain;
using Audit.Domain.Common;
using Audit.Domain.Records;

namespace Audit.Domain.Tests.Support;

/// <summary>Synthetic audit entries and chains (ADR-010), and assertions on <see cref="Result{T}"/>.</summary>
internal static class Synthetic
{
    /// <summary>A fixed instant, at microsecond precision.</summary>
    public static readonly DateTimeOffset Now = new(2026, 12, 1, 8, 1, 5, 104, 211, TimeSpan.Zero);

    /// <summary>A W3C traceparent with the trace id <c>4bf92f3577b34da6a3ce929d0e0e4736</c>.</summary>
    public const string TraceParent = "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01";

    /// <summary>Creates the entry of a synthetic <c>alert-raised</c> event.</summary>
    /// <param name="caseId">The case; a new one by default.</param>
    /// <param name="occurredAt">When the event occurred; <see cref="Now"/> by default.</param>
    /// <returns>The entry.</returns>
    public static AuditEntry AlertRaised(Guid? caseId = null, DateTimeOffset? occurredAt = null)
    {
        var payload = $$"""
            {"alertId":"{{Guid.CreateVersion7()}}","caseId":"{{caseId ?? Guid.CreateVersion7()}}","alertType":"threshold","severity":"critical","raisedAt":"2026-12-01T08:01:05.104211+00:00","ruleCode":"threshold.oxygen-saturation","ruleVersion":1}
            """;
        return AuditEntry.FromEvent(Guid.CreateVersion7(), "carebridge.monitoring.alert-raised", 1, occurredAt ?? Now, TraceParent, payload).ShouldSucceed();
    }

    /// <summary>Creates the entry of a synthetic <c>task-completed</c> event, with an actor.</summary>
    /// <param name="actorUserId">The completing user.</param>
    /// <returns>The entry.</returns>
    public static AuditEntry TaskCompleted(Guid actorUserId)
    {
        var payload = $$"""
            {"taskId":"{{Guid.CreateVersion7()}}","caseId":"{{Guid.CreateVersion7()}}","completedByUserId":"{{actorUserId}}","completedAt":"2026-12-01T09:00:00+00:00","alertId":null,"milestoneId":null}
            """;
        return AuditEntry.FromEvent(Guid.CreateVersion7(), "carebridge.coordination.task-completed", 1, Now, null, payload).ShouldSucceed();
    }

    /// <summary>Appends entries to a new chain, one record per entry.</summary>
    /// <param name="entries">The entries.</param>
    /// <returns>The records, in sequence order.</returns>
    public static IReadOnlyList<AuditRecord> Chain(IEnumerable<AuditEntry> entries)
    {
        var records = new List<AuditRecord>();
        var head = ChainHead.Genesis;
        foreach (var entry in entries)
        {
            var record = AuditRecord.Append(entry, head, Guid.CreateVersion7(), Now.AddSeconds(records.Count));
            records.Add(record);
            head = record.AsHead;
        }

        return records;
    }

    /// <summary>A chain of <paramref name="count"/> alert-raised records.</summary>
    /// <param name="count">The number of records.</param>
    /// <returns>The records.</returns>
    public static IReadOnlyList<AuditRecord> Chain(int count) =>
        Chain(Enumerable.Range(0, count).Select(_ => AlertRaised()));

    public static T ShouldSucceed<T>(this Result<T> result)
        where T : notnull =>
        result switch
        {
            T value => value,
            DomainError error => throw new ShouldAssertException($"Expected success but got {error}."),
        };

    public static DomainError.ValidationFailed ShouldFailOn<T>(this Result<T> result, string field)
        where T : notnull
    {
        var error = result.Error.ShouldBeOfType<DomainError.ValidationFailed>();
        error.Field.ShouldBe(field);
        return error;
    }
}
