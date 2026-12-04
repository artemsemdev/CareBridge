using Audit.Domain.Records;

namespace Audit.Domain.Chain;

/// <summary>
/// Verifies the audit chain one record at a time, in sequence order, so a caller can stream the log instead of loading
/// it: <see cref="Accept"/> each record until it returns <see langword="false"/> or the records run out, then read
/// <see cref="Status"/>.
/// </summary>
/// <remarks>
/// Each record must have the next sequence number (a deleted record leaves a gap), link to the previous record's hash
/// (a replaced record breaks the link of the one after it) and hash to its stored hash (a changed field breaks the
/// record itself). The first failure is reported; nothing after it is checked. A record removed from the end of the
/// log leaves no trace in the chain itself: that needs an anchor outside the database (docs/architecture/audit-log.md).
/// </remarks>
public sealed class ChainVerifier
{
    private ChainHead _head = ChainHead.Genesis;
    private long _count;
    private ChainBroken? _broken;

    /// <summary>Gets the result so far: intact up to the last accepted record, or the first broken link.</summary>
    public ChainStatus Status => _broken is { } broken ? broken : new ChainIntact(_count, _head.Sequence, _head.Hash);

    /// <summary>Verifies the chain of a sequence of records, in sequence order.</summary>
    /// <param name="records">The records, ordered by sequence number.</param>
    /// <returns>The result.</returns>
    public static ChainStatus Verify(IEnumerable<AuditRecord> records)
    {
        ArgumentNullException.ThrowIfNull(records);

        var verifier = new ChainVerifier();
        foreach (var record in records)
        {
            if (!verifier.Accept(record))
            {
                break;
            }
        }

        return verifier.Status;
    }

    /// <summary>Verifies the next record.</summary>
    /// <param name="record">The record with the next sequence number.</param>
    /// <returns><see langword="true"/> while the chain holds; <see langword="false"/> once it is broken.</returns>
    public bool Accept(AuditRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (_broken is not null)
        {
            return false;
        }

        var reason = Check(record);
        if (reason is { } broken)
        {
            var sequence = broken == ChainBreak.SequenceGap ? _head.Sequence + 1 : record.Sequence;
            _broken = new ChainBroken(sequence, broken, _count, _head.Sequence, _head.Hash);
            return false;
        }

        _head = record.AsHead;
        _count++;
        return true;
    }

    private ChainBreak? Check(AuditRecord record)
    {
        if (record.Sequence != _head.Sequence + 1)
        {
            return ChainBreak.SequenceGap;
        }

        if (!string.Equals(record.PreviousHash, _head.Hash, StringComparison.Ordinal))
        {
            return ChainBreak.PreviousHashMismatch;
        }

        if (record.HashVersion != AuditRecordHash.Version)
        {
            return ChainBreak.UnknownHashVersion;
        }

        return string.Equals(AuditRecordHash.Compute(record), record.Hash, StringComparison.Ordinal)
            ? null
            : ChainBreak.HashMismatch;
    }
}
