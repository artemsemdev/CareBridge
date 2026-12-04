namespace Audit.Domain.Chain;

/// <summary>
/// The result of verifying the audit chain: intact, or broken at a record. A C# 15 union, so a <c>switch</c> over the
/// two cases is exhaustive.
/// </summary>
public union ChainStatus(ChainIntact, ChainBroken);

/// <summary>Every record links to the one before it and hashes to its stored hash.</summary>
/// <param name="RecordCount">How many records were verified.</param>
/// <param name="LastSequence">The last record's sequence number; 0 for an empty log.</param>
/// <param name="LastHash">The last record's hash; <see cref="ChainHead.GenesisHash"/> for an empty log.</param>
public sealed record ChainIntact(long RecordCount, long LastSequence, string LastHash);

/// <summary>The first record at which the chain does not hold, and why.</summary>
/// <param name="Sequence">
/// The sequence number of the first broken link: the record that fails, or for a gap the sequence number that is
/// missing.
/// </param>
/// <param name="Reason">Why the link is broken.</param>
/// <param name="VerifiedCount">How many records before it verified.</param>
/// <param name="LastIntactSequence">The sequence number of the last record that verified; 0 if none did.</param>
/// <param name="LastIntactHash">The hash of the last record that verified; <see cref="ChainHead.GenesisHash"/> if none did.</param>
public sealed record ChainBroken(long Sequence, ChainBreak Reason, long VerifiedCount, long LastIntactSequence, string LastIntactHash)
{
    /// <summary>Gets a sentence that explains <see cref="Reason"/>, for the API response and the logs. Never a stored value.</summary>
    public string Explanation => Reason switch
    {
        ChainBreak.SequenceGap => $"Record {Sequence} is missing: the record after {LastIntactSequence} has another sequence number.",
        ChainBreak.PreviousHashMismatch => $"Record {Sequence} does not link to record {LastIntactSequence}: its previous hash differs from that record's hash.",
        ChainBreak.HashMismatch => $"Record {Sequence} was changed: its fields no longer hash to its stored hash.",
        ChainBreak.UnknownHashVersion => $"Record {Sequence} names a hash version this service cannot compute.",
        _ => $"Record {Sequence} does not verify.",
    };
}

/// <summary>Why a link of the chain is broken.</summary>
public enum ChainBreak
{
    /// <summary>A sequence number is missing or out of order: a record was deleted or renumbered.</summary>
    SequenceGap,

    /// <summary>The record's previous hash is not the previous record's hash: a record was replaced or re-linked.</summary>
    PreviousHashMismatch,

    /// <summary>The record's fields do not hash to its stored hash: the record was changed.</summary>
    HashMismatch,

    /// <summary>The record names a canonical form version that this verifier does not know.</summary>
    UnknownHashVersion,
}
