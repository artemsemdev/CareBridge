using Audit.Domain.Chain;

namespace Audit.Domain.Records;

/// <summary>
/// One entry of the tamper-evident audit log: an integration event as the audit context received it, with its place in
/// the hash chain. Records are created once (<see cref="Append"/>) and never change; the database lets the API insert
/// and read them only (docs/architecture/audit-log.md).
/// </summary>
/// <remarks>
/// <see cref="Hash"/> is the SHA-256 of the record's canonical form (<see cref="AuditRecordHash"/>), which includes
/// <see cref="PreviousHash"/>, the hash of the record with the previous <see cref="Sequence"/>. Sequence numbers start at
/// 1 and have no gaps.
/// </remarks>
public sealed class AuditRecord
{
    // For EF Core, which materializes stored records through the properties.
    private AuditRecord()
    {
        EventType = string.Empty;
        Source = string.Empty;
        SubjectType = string.Empty;
        Payload = string.Empty;
        PreviousHash = string.Empty;
        Hash = string.Empty;
    }

    private AuditRecord(Guid id, long sequence, AuditEntry entry, DateTimeOffset recordedAt, string previousHash)
    {
        Id = id;
        Sequence = sequence;
        EventId = entry.EventId;
        EventType = entry.EventType;
        EventVersion = entry.EventVersion;
        Source = entry.Source;
        OccurredAt = entry.OccurredAt;
        RecordedAt = AuditTime.Normalize(recordedAt);
        SubjectType = entry.SubjectType;
        SubjectId = entry.SubjectId;
        CaseId = entry.CaseId;
        ActorUserId = entry.ActorUserId;
        TraceId = entry.TraceId;
        Payload = entry.Payload;
        HashVersion = AuditRecordHash.Version;
        PreviousHash = previousHash;
        Hash = AuditRecordHash.Compute(this);
    }

    /// <summary>Gets the record's id.</summary>
    public Guid Id { get; private set; }

    /// <summary>Gets the record's position in the chain, from 1.</summary>
    public long Sequence { get; private set; }

    /// <summary>Gets the id of the event the record is about: unique in the log.</summary>
    public Guid EventId { get; private set; }

    /// <summary>Gets the event's contract type name, for example <c>carebridge.monitoring.alert-raised</c>.</summary>
    public string EventType { get; private set; }

    /// <summary>Gets the event's payload version.</summary>
    public int EventVersion { get; private set; }

    /// <summary>Gets the context that published the event, for example <c>monitoring</c>.</summary>
    public string Source { get; private set; }

    /// <summary>Gets when the event occurred, in UTC.</summary>
    public DateTimeOffset OccurredAt { get; private set; }

    /// <summary>Gets when the audit context stored the record, in UTC.</summary>
    public DateTimeOffset RecordedAt { get; private set; }

    /// <summary>Gets the kind of aggregate the event is about, for example <c>alert</c>.</summary>
    public string SubjectType { get; private set; }

    /// <summary>Gets the aggregate the event is about.</summary>
    public Guid SubjectId { get; private set; }

    /// <summary>Gets the case the event belongs to, if it names one.</summary>
    public Guid? CaseId { get; private set; }

    /// <summary>Gets the user who acted, if the event names one.</summary>
    public Guid? ActorUserId { get; private set; }

    /// <summary>Gets the producer's W3C trace id, if the message carried one.</summary>
    public string? TraceId { get; private set; }

    /// <summary>Gets the event's payload, as canonical JSON when appended.</summary>
    public string Payload { get; private set; }

    /// <summary>Gets the version of the canonical form <see cref="Hash"/> was computed with.</summary>
    public int HashVersion { get; private set; }

    /// <summary>Gets the hash of the previous record, or <see cref="ChainHead.GenesisHash"/> for the first.</summary>
    public string PreviousHash { get; private set; }

    /// <summary>Gets the record's own hash.</summary>
    public string Hash { get; private set; }

    /// <summary>Gets the chain head this record forms: the record the next one links to.</summary>
    public ChainHead AsHead => new(Sequence, Hash);

    /// <summary>
    /// Appends an entry to the chain: the record gets the sequence number after <paramref name="head"/>, links to its hash
    /// and is hashed. The caller must hold the chain's append lock from reading the head until the record is stored, so
    /// no two records claim the same place (the store's unique sequence is the last line of defense).
    /// </summary>
    /// <param name="entry">The entry.</param>
    /// <param name="head">The current end of the chain; <see cref="ChainHead.Genesis"/> for an empty log.</param>
    /// <param name="id">The new record's id.</param>
    /// <param name="recordedAt">When the record is stored.</param>
    /// <returns>The record.</returns>
    public static AuditRecord Append(AuditEntry entry, ChainHead head, Guid id, DateTimeOffset recordedAt)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(head);
        if (id == Guid.Empty)
        {
            throw new ArgumentException("The record id must not be empty.", nameof(id));
        }

        return new AuditRecord(id, head.Sequence + 1, entry, recordedAt, head.Hash);
    }

    /// <summary>
    /// Returns a copy of the record with some stored values replaced, as a row changed in the database behind the
    /// application's back would read: the hashes are copied, not recomputed. For tamper-detection tests and drills only;
    /// the application never changes a record.
    /// </summary>
    /// <param name="change">Changes the copy's stored values.</param>
    /// <returns>The altered copy.</returns>
    public AuditRecord AlteredCopy(Action<StoredValues> change)
    {
        ArgumentNullException.ThrowIfNull(change);

        var values = new StoredValues
        {
            Sequence = Sequence,
            EventType = EventType,
            OccurredAt = OccurredAt,
            CaseId = CaseId,
            ActorUserId = ActorUserId,
            Payload = Payload,
            HashVersion = HashVersion,
            PreviousHash = PreviousHash,
            Hash = Hash,
        };
        change(values);

        var copy = (AuditRecord)MemberwiseClone();
        copy.Sequence = values.Sequence;
        copy.EventType = values.EventType;
        copy.OccurredAt = values.OccurredAt;
        copy.CaseId = values.CaseId;
        copy.ActorUserId = values.ActorUserId;
        copy.Payload = values.Payload;
        copy.HashVersion = values.HashVersion;
        copy.PreviousHash = values.PreviousHash;
        copy.Hash = values.Hash;
        return copy;
    }

    /// <summary>The stored values <see cref="AlteredCopy"/> can replace.</summary>
    public sealed class StoredValues
    {
        /// <summary>Gets or sets the sequence number.</summary>
        public long Sequence { get; set; }

        /// <summary>Gets or sets the event type.</summary>
        public string EventType { get; set; } = string.Empty;

        /// <summary>Gets or sets when the event occurred.</summary>
        public DateTimeOffset OccurredAt { get; set; }

        /// <summary>Gets or sets the case.</summary>
        public Guid? CaseId { get; set; }

        /// <summary>Gets or sets the actor.</summary>
        public Guid? ActorUserId { get; set; }

        /// <summary>Gets or sets the payload.</summary>
        public string Payload { get; set; } = string.Empty;

        /// <summary>Gets or sets the hash version.</summary>
        public int HashVersion { get; set; }

        /// <summary>Gets or sets the previous hash.</summary>
        public string PreviousHash { get; set; } = string.Empty;

        /// <summary>Gets or sets the hash.</summary>
        public string Hash { get; set; } = string.Empty;
    }
}
