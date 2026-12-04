namespace Audit.Domain.Chain;

/// <summary>The end of the chain: the sequence number and hash of the last record, which the next record links to.</summary>
/// <param name="Sequence">The last record's sequence number; 0 before the first record.</param>
/// <param name="Hash">The last record's hash; <see cref="GenesisHash"/> before the first record.</param>
public sealed record ChainHead(long Sequence, string Hash)
{
    /// <summary>The previous hash of the first record: 64 zeros, the width of a SHA-256 hash in hex.</summary>
    public static readonly string GenesisHash = new('0', AuditRecordHash.HexLength);

    /// <summary>Gets the head of an empty chain.</summary>
    public static ChainHead Genesis { get; } = new(0, GenesisHash);
}
