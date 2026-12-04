using System.Text.Json;
using Audit.Domain.Records;

namespace Audit.Api.Features.Shared;

/// <summary>
/// An audit record in a list: what happened, to what, in which case, by whom and when. The payload and the hashes are
/// left out; <c>GET /api/v1/audit-records/{id}</c> returns them.
/// </summary>
/// <param name="Id">The record's id.</param>
/// <param name="Sequence">The record's position in the hash chain, from 1.</param>
/// <param name="EventId">The audited event's id.</param>
/// <param name="EventType">The event's contract type name, for example <c>carebridge.monitoring.alert-raised</c>.</param>
/// <param name="EventVersion">The event's payload version.</param>
/// <param name="Source">The context that published the event, for example <c>monitoring</c>.</param>
/// <param name="OccurredAt">When the event occurred, in UTC.</param>
/// <param name="RecordedAt">When the audit log stored it, in UTC.</param>
/// <param name="SubjectType">The kind of aggregate the event is about, for example <c>alert</c>.</param>
/// <param name="SubjectId">The aggregate the event is about.</param>
/// <param name="CaseId">The case the event belongs to, if any.</param>
/// <param name="ActorId">The user who acted, if the event names one; <see langword="null"/> for an event the system raised or one that names no user.</param>
/// <param name="TraceId">The W3C trace id of the request or message that produced the event, if known.</param>
internal sealed record AuditRecordSummary(
    Guid Id,
    long Sequence,
    Guid EventId,
    string EventType,
    int EventVersion,
    string Source,
    DateTimeOffset OccurredAt,
    DateTimeOffset RecordedAt,
    string SubjectType,
    Guid SubjectId,
    Guid? CaseId,
    Guid? ActorId,
    string? TraceId)
{
    /// <summary>Maps a record.</summary>
    /// <param name="record">The record.</param>
    /// <returns>The summary.</returns>
    public static AuditRecordSummary From(AuditRecord record) => new(
        record.Id,
        record.Sequence,
        record.EventId,
        record.EventType,
        record.EventVersion,
        record.Source,
        record.OccurredAt,
        record.RecordedAt,
        record.SubjectType,
        record.SubjectId,
        record.CaseId,
        record.ActorUserId,
        record.TraceId);
}

/// <summary>One audit record with its payload and its links in the hash chain.</summary>
/// <param name="Id">The record's id.</param>
/// <param name="Sequence">The record's position in the hash chain, from 1.</param>
/// <param name="EventId">The audited event's id.</param>
/// <param name="EventType">The event's contract type name.</param>
/// <param name="EventVersion">The event's payload version.</param>
/// <param name="Source">The context that published the event.</param>
/// <param name="OccurredAt">When the event occurred, in UTC.</param>
/// <param name="RecordedAt">When the audit log stored it, in UTC.</param>
/// <param name="SubjectType">The kind of aggregate the event is about.</param>
/// <param name="SubjectId">The aggregate the event is about.</param>
/// <param name="CaseId">The case the event belongs to, if any.</param>
/// <param name="ActorId">The user who acted, if the event names one.</param>
/// <param name="TraceId">The W3C trace id of the producer, if known.</param>
/// <param name="Payload">The event's payload as the bus carried it: identifiers, codes, statuses and timestamps (PHI-minimized by the contract).</param>
/// <param name="HashVersion">The version of the canonical form the hash covers.</param>
/// <param name="PreviousHash">The hash of the record before it (64 zeros for the first record).</param>
/// <param name="Hash">The record's SHA-256 hash, lowercase hex.</param>
internal sealed record AuditRecordResponse(
    Guid Id,
    long Sequence,
    Guid EventId,
    string EventType,
    int EventVersion,
    string Source,
    DateTimeOffset OccurredAt,
    DateTimeOffset RecordedAt,
    string SubjectType,
    Guid SubjectId,
    Guid? CaseId,
    Guid? ActorId,
    string? TraceId,
    JsonElement Payload,
    int HashVersion,
    string PreviousHash,
    string Hash)
{
    /// <summary>Maps a record.</summary>
    /// <param name="record">The record.</param>
    /// <returns>The response.</returns>
    public static AuditRecordResponse From(AuditRecord record) => new(
        record.Id,
        record.Sequence,
        record.EventId,
        record.EventType,
        record.EventVersion,
        record.Source,
        record.OccurredAt,
        record.RecordedAt,
        record.SubjectType,
        record.SubjectId,
        record.CaseId,
        record.ActorUserId,
        record.TraceId,
        JsonElement.Parse(record.Payload),
        record.HashVersion,
        record.PreviousHash,
        record.Hash);
}
