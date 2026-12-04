using Audit.Domain.Chain;
using Audit.Domain.Records;
using Audit.Domain.Tests.Support;

namespace Audit.Domain.Tests.Chain;

/// <summary>Verifying the chain: intact, or the first broken link and why.</summary>
public sealed class ChainVerifierTests
{
    [Fact]
    public void Verify_EmptyLog_IsIntactAtGenesis()
    {
        var status = ChainVerifier.Verify([]);

        status.Value.ShouldBe(new ChainIntact(0, 0, ChainHead.GenesisHash));
    }

    [Fact]
    public void Verify_AppendedChain_IsIntactWithTheLastHash()
    {
        var chain = Synthetic.Chain(5);

        var status = ChainVerifier.Verify(chain);

        status.Value.ShouldBe(new ChainIntact(5, 5, chain[^1].Hash));
    }

    [Fact]
    public void Verify_ChangedRecord_IsBrokenAtThatRecord_ByAHashMismatch()
    {
        var chain = Synthetic.Chain(5).ToList();
        chain[2] = chain[2].AlteredCopy(values => values.CaseId = Guid.CreateVersion7());

        var broken = ChainVerifier.Verify(chain).Value.ShouldBeOfType<ChainBroken>();

        broken.ShouldBe(new ChainBroken(3, ChainBreak.HashMismatch, 2, 2, chain[1].Hash));
        broken.Explanation.ShouldBe("Record 3 was changed: its fields no longer hash to its stored hash.");
    }

    [Fact]
    public void Verify_ChangedAndRehashedRecord_IsBrokenAtTheNextRecord_ByItsLink()
    {
        var chain = Synthetic.Chain(5).ToList();
        var forged = chain[2].AlteredCopy(values => values.Payload = """{"alertId":"019a8f3e-5f10-7c22-8b11-2a4c6e8f0b13"}""");
        chain[2] = forged.AlteredCopy(values => values.Hash = AuditRecordHash.Compute(forged));

        var broken = ChainVerifier.Verify(chain).Value.ShouldBeOfType<ChainBroken>();

        broken.Sequence.ShouldBe(4);
        broken.Reason.ShouldBe(ChainBreak.PreviousHashMismatch);
        broken.VerifiedCount.ShouldBe(3);
    }

    [Fact]
    public void Verify_DeletedRecord_IsBrokenAtTheMissingSequence()
    {
        var chain = Synthetic.Chain(5).ToList();
        chain.RemoveAt(1);

        var broken = ChainVerifier.Verify(chain).Value.ShouldBeOfType<ChainBroken>();

        broken.ShouldBe(new ChainBroken(2, ChainBreak.SequenceGap, 1, 1, chain[0].Hash));
    }

    [Fact]
    public void Verify_UnknownHashVersion_IsBrokenAtThatRecord()
    {
        var chain = Synthetic.Chain(2).ToList();
        chain[1] = chain[1].AlteredCopy(values => values.HashVersion = 99);

        ChainVerifier.Verify(chain).Value.ShouldBeOfType<ChainBroken>().Reason.ShouldBe(ChainBreak.UnknownHashVersion);
    }

    [Fact]
    public void Verify_TruncatedTail_StaysIntact_TheLastHashShowsIt()
    {
        // A record removed from the end leaves no broken link: only an earlier verification's last hash (an anchor) shows it.
        var chain = Synthetic.Chain(5);

        var status = ChainVerifier.Verify(chain.Take(4)).Value.ShouldBeOfType<ChainIntact>();

        status.LastSequence.ShouldBe(4);
        status.LastHash.ShouldNotBe(chain[^1].Hash);
    }

    [Fact]
    public void Accept_AfterABreak_RefusesEveryRecord()
    {
        var chain = Synthetic.Chain(3);
        var verifier = new ChainVerifier();

        verifier.Accept(chain[1]).ShouldBeFalse();
        verifier.Accept(chain[0]).ShouldBeFalse();

        verifier.Status.Value.ShouldBeOfType<ChainBroken>().Sequence.ShouldBe(1);
    }

    [Fact]
    public void Explanation_NamesEveryReason()
    {
        foreach (var reason in Enum.GetValues<ChainBreak>())
        {
            new ChainBroken(7, reason, 6, 6, ChainHead.GenesisHash).Explanation.ShouldStartWith("Record 7 ");
        }

        new ChainBroken(7, (ChainBreak)99, 6, 6, ChainHead.GenesisHash).Explanation.ShouldBe("Record 7 does not verify.");
    }

    [Fact]
    public void Append_EmptyId_Throws() =>
        Should.Throw<ArgumentException>(() => AuditRecord.Append(Synthetic.AlertRaised(), ChainHead.Genesis, Guid.Empty, Synthetic.Now));
}
