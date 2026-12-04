using System.Text.RegularExpressions;
using Audit.Domain.Common;

namespace Audit.Domain.Records;

/// <summary>
/// Which records an auditor asks for: any combination of a case, an actor, an event type, a subject (the kind of
/// aggregate, and one aggregate) and a range of occurrence times. The criteria combine with AND; both ends of the range
/// are included.
/// </summary>
public sealed partial record AuditRecordFilter
{
    private AuditRecordFilter(Guid? caseId, Guid? actorUserId, string? eventType, string? subjectType, Guid? subjectId, DateTimeOffset? from, DateTimeOffset? to)
    {
        CaseId = caseId;
        ActorUserId = actorUserId;
        EventType = eventType;
        SubjectType = subjectType;
        SubjectId = subjectId;
        From = from;
        To = to;
    }

    /// <summary>Gets a filter that matches every record.</summary>
    public static AuditRecordFilter All { get; } = new(null, null, null, null, null, null, null);

    /// <summary>Gets the case the records must belong to.</summary>
    public Guid? CaseId { get; }

    /// <summary>Gets the user who must have acted.</summary>
    public Guid? ActorUserId { get; }

    /// <summary>Gets the contract type name the records must have, for example <c>carebridge.monitoring.alert-raised</c>.</summary>
    public string? EventType { get; }

    /// <summary>Gets the kind of aggregate the records must be about, for example <c>alert</c> or <c>care-plan</c>.</summary>
    public string? SubjectType { get; }

    /// <summary>Gets the aggregate the records must be about.</summary>
    public Guid? SubjectId { get; }

    /// <summary>Gets the earliest occurrence time, included, in UTC at microsecond precision.</summary>
    public DateTimeOffset? From { get; }

    /// <summary>Gets the latest occurrence time, included, in UTC at microsecond precision.</summary>
    public DateTimeOffset? To { get; }

    /// <summary>Validates and creates a filter.</summary>
    /// <param name="caseId">The case, or <see langword="null"/> for any.</param>
    /// <param name="actorUserId">The actor, or <see langword="null"/> for any.</param>
    /// <param name="eventType">The event type, or <see langword="null"/> for any.</param>
    /// <param name="from">The earliest occurrence time, or <see langword="null"/>.</param>
    /// <param name="to">The latest occurrence time, or <see langword="null"/>.</param>
    /// <param name="subjectType">The kind of aggregate, or <see langword="null"/> for any.</param>
    /// <param name="subjectId">The aggregate, or <see langword="null"/> for any.</param>
    /// <returns>The filter, or why it is invalid.</returns>
    public static Result<AuditRecordFilter> Create(
        Guid? caseId,
        Guid? actorUserId,
        string? eventType,
        DateTimeOffset? from,
        DateTimeOffset? to,
        string? subjectType = null,
        Guid? subjectId = null)
    {
        if (caseId == Guid.Empty)
        {
            return new DomainError.ValidationFailed("caseId", "must not be the empty uuid");
        }

        if (actorUserId == Guid.Empty)
        {
            return new DomainError.ValidationFailed("actorId", "must not be the empty uuid");
        }

        if (eventType is not null && !AuditEntry.IsEventType(eventType))
        {
            return new DomainError.ValidationFailed("eventType", "must be a contract type name: carebridge.<context>.<event>");
        }

        if (subjectType is not null && (subjectType.Length > AuditEntry.MaxSubjectTypeLength || !SubjectTypePattern().IsMatch(subjectType)))
        {
            return new DomainError.ValidationFailed("subjectType", $"must be an aggregate name in kebab case, at most {AuditEntry.MaxSubjectTypeLength} characters");
        }

        if (subjectId == Guid.Empty)
        {
            return new DomainError.ValidationFailed("subjectId", "must not be the empty uuid");
        }

        DateTimeOffset? start = from is { } f ? AuditTime.Normalize(f) : null;
        DateTimeOffset? end = to is { } t ? AuditTime.Normalize(t) : null;
        if (start > end)
        {
            return new DomainError.ValidationFailed("from", "must not be after to");
        }

        return new AuditRecordFilter(caseId, actorUserId, eventType, subjectType, subjectId, start, end);
    }

    /// <summary>Checks whether a record matches the filter (the store translates the same criteria to SQL).</summary>
    /// <param name="record">The record.</param>
    /// <returns><see langword="true"/> when every criterion holds.</returns>
    public bool Matches(AuditRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        return (CaseId is null || record.CaseId == CaseId)
            && (ActorUserId is null || record.ActorUserId == ActorUserId)
            && (EventType is null || string.Equals(record.EventType, EventType, StringComparison.Ordinal))
            && (SubjectType is null || string.Equals(record.SubjectType, SubjectType, StringComparison.Ordinal))
            && (SubjectId is null || record.SubjectId == SubjectId)
            && (From is null || record.OccurredAt >= From)
            && (To is null || record.OccurredAt <= To);
    }

    [GeneratedRegex("^[a-z][a-z0-9]*(-[a-z0-9]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex SubjectTypePattern();
}
