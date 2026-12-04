using Audit.Domain.Chain;
using Audit.Domain.Records;
using Audit.Domain.Tests.Support;

namespace Audit.Domain.Tests.Chain;

/// <summary>
/// The record hash: SHA-256 over a canonical form that is stable (a stored record hashes the same when read back) and
/// covers every stored field (any change shows).
/// </summary>
public sealed class AuditRecordHashTests
{
    private static readonly AuditEntry Entry = AuditEntry.FromEvent(
        Guid.Parse("019a8f3e-5f10-7c22-8b11-2a4c6e8f0b14"),
        "carebridge.coordination.task-completed",
        1,
        Synthetic.Now,
        Synthetic.TraceParent,
        """{"taskId":"019a8f3e-6b2c-7d41-9e0a-3c5b7d9f1a24","caseId":"019a8f3d-1e2f-7a30-9c4d-5e6f7a8b9c0d","completedByUserId":"019a8f3d-0000-7000-8000-000000000001","completedAt":"2026-12-01T09:00:00+00:00"}""")
        .ShouldSucceed();

    private static readonly AuditRecord Record = AuditRecord.Append(
        Entry, ChainHead.Genesis, Guid.Parse("019a8f3e-7c40-7e52-8f1b-4d6e8a0c2e35"), Synthetic.Now.AddMilliseconds(120));

    [Fact]
    public void CanonicalForm_Version1_IsThisExactText()
    {
        // The canonical form is a contract with every stored hash: changing it needs a new hash version, never an edit.
        AuditRecordHash.CanonicalForm(Record).ShouldBe(
            """{"actorUserId":"019a8f3d-0000-7000-8000-000000000001","caseId":"019a8f3d-1e2f-7a30-9c4d-5e6f7a8b9c0d","eventId":"019a8f3e-5f10-7c22-8b11-2a4c6e8f0b14","eventType":"carebridge.coordination.task-completed","eventVersion":1,"hashVersion":1,"occurredAt":"2026-12-01T08:01:05.104211Z","payload":{"caseId":"019a8f3d-1e2f-7a30-9c4d-5e6f7a8b9c0d","completedAt":"2026-12-01T09:00:00+00:00","completedByUserId":"019a8f3d-0000-7000-8000-000000000001","taskId":"019a8f3e-6b2c-7d41-9e0a-3c5b7d9f1a24"},"previousHash":"0000000000000000000000000000000000000000000000000000000000000000","recordId":"019a8f3e-7c40-7e52-8f1b-4d6e8a0c2e35","recordedAt":"2026-12-01T08:01:05.224211Z","sequence":1,"source":"coordination","subjectId":"019a8f3e-6b2c-7d41-9e0a-3c5b7d9f1a24","subjectType":"task","traceId":"4bf92f3577b34da6a3ce929d0e0e4736"}""");
    }

    [Fact]
    public void Compute_IsTheLowercaseSha256OfTheCanonicalForm()
    {
        var hash = AuditRecordHash.Compute(Record);

        hash.ShouldMatch("^[0-9a-f]{64}$");
        hash.ShouldBe(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(AuditRecordHash.CanonicalForm(Record)))));
        Record.Hash.ShouldBe(hash);
        Record.PreviousHash.ShouldBe(ChainHead.GenesisHash);
        Record.Sequence.ShouldBe(1);
        Record.HashVersion.ShouldBe(AuditRecordHash.Version);
    }

    [Fact]
    public void Compute_PayloadStoredInAnotherLayout_HashesTheSame()
    {
        // What jsonb hands back: keys in its own order, spaces after separators.
        var readBack = Record.AlteredCopy(values => values.Payload =
            """{"taskId": "019a8f3e-6b2c-7d41-9e0a-3c5b7d9f1a24", "caseId": "019a8f3d-1e2f-7a30-9c4d-5e6f7a8b9c0d", "completedAt": "2026-12-01T09:00:00+00:00", "completedByUserId": "019a8f3d-0000-7000-8000-000000000001"}""");

        AuditRecordHash.Compute(readBack).ShouldBe(Record.Hash);
    }

    [Fact]
    public void Compute_InstantInAnotherOffset_HashesTheSame() =>
        AuditRecordHash.Compute(Record.AlteredCopy(values => values.OccurredAt = Record.OccurredAt.ToOffset(TimeSpan.FromHours(2))))
            .ShouldBe(Record.Hash);

    public static TheoryData<string> ChangedFields =>
        ["sequence", "eventType", "occurredAt", "caseId", "actorUserId", "payload", "previousHash", "nonJsonPayload"];

    [Theory]
    [MemberData(nameof(ChangedFields))]
    public void Compute_AnyStoredFieldChanged_HashesDifferently(string field)
    {
        var altered = Record.AlteredCopy(values =>
        {
            switch (field)
            {
                case "sequence": values.Sequence = 2; break;
                case "eventType": values.EventType = "carebridge.coordination.task-created"; break;
                case "occurredAt": values.OccurredAt = values.OccurredAt.AddTicks(10); break;
                case "caseId": values.CaseId = Guid.CreateVersion7(); break;
                case "actorUserId": values.ActorUserId = null; break;
                case "payload": values.Payload = values.Payload.Replace("09:00:00", "09:00:01", StringComparison.Ordinal); break;
                case "previousHash": values.PreviousHash = new string('a', 64); break;
                case "nonJsonPayload": values.Payload = "{ not json"; break;
            }
        });

        AuditRecordHash.Compute(altered).ShouldNotBe(Record.Hash);
    }
}
