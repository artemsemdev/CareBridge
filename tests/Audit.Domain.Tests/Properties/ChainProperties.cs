using System.Text.Json.Nodes;
using Audit.Domain.Chain;
using Audit.Domain.Records;
using Audit.Domain.Tests.Support;
using CsCheck;

namespace Audit.Domain.Tests.Properties;

/// <summary>Properties of the canonical form and the hash chain over generated payloads and chains (CsCheck).</summary>
public sealed class ChainProperties
{
    private static readonly string[] Keys = ["alertId", "caseId", "severity", "ruleCode", "n", "Z", "_x", "é", "list", "nested"];

    /// <summary>A JSON leaf: a string (with quotes, escapes and non-ASCII), a number, a boolean or null.</summary>
    private static readonly Gen<JsonNode?> Leaf = Gen.OneOf<JsonNode?>(
        Gen.String.Select(text => (JsonNode?)JsonValue.Create(text)),
        Gen.Int.Select(number => (JsonNode?)JsonValue.Create(number)),
        Gen.Decimal[-1_000_000m, 1_000_000m].Select(number => (JsonNode?)JsonValue.Create(number)),
        Gen.Bool.Select(flag => (JsonNode?)JsonValue.Create(flag)),
        Gen.Bool.Select(_ => (JsonNode?)null));

    /// <summary>A JSON value nested up to two levels: leaves, arrays and objects.</summary>
    private static readonly Gen<JsonNode?> Value = Nest(Nest(Leaf));

    private static readonly Gen<JsonObject> Payload = ObjectOf(Value).Select(node => (JsonObject)node!);

    [Fact]
    public void Canonicalize_IsIdempotent_AndIgnoresKeyOrderAndWhitespace() =>
        Payload.Sample(payload =>
        {
            var canonical = CanonicalJson.TryCanonicalize(payload.ToJsonString()).ShouldNotBeNull();

            CanonicalJson.TryCanonicalize(canonical).ShouldBe(canonical);
            CanonicalJson.TryCanonicalize(Reversed(payload).ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }))
                .ShouldBe(canonical);
        });

    [Fact]
    public void AppendedChain_AlwaysVerifiesIntact_WithItsLastHash() =>
        Gen.Int[0, 12].Sample(count =>
        {
            var chain = Synthetic.Chain(count);

            ChainVerifier.Verify(chain).Value.ShouldBe(new ChainIntact(count, count, count == 0 ? ChainHead.GenesisHash : chain[^1].Hash));
        }, iter: 50);

    [Fact]
    public void AnyChangedRecord_IsTheFirstBrokenLink() =>
        Gen.Select(Gen.Int[1, 8], Gen.Int[0, 7], Gen.Int[0, 3]).Sample((count, at, field) =>
        {
            var chain = Synthetic.Chain(count).ToList();
            var index = at % count;
            chain[index] = chain[index].AlteredCopy(values =>
            {
                switch (field)
                {
                    case 0: values.CaseId = Guid.CreateVersion7(); break;
                    case 1: values.OccurredAt = values.OccurredAt.AddSeconds(1); break;
                    case 2: values.Payload = values.Payload.Replace("critical", "low", StringComparison.Ordinal); break;
                    default: values.EventType = "carebridge.monitoring.alert-resolved"; break;
                }
            });

            var broken = ChainVerifier.Verify(chain).Value.ShouldBeOfType<ChainBroken>();
            broken.Sequence.ShouldBe(index + 1);
            broken.Reason.ShouldBe(ChainBreak.HashMismatch);
            broken.VerifiedCount.ShouldBe(index);
        }, iter: 100);

    [Fact]
    public void Hash_OfTheSameEntryAndPlace_IsDeterministic() =>
        Payload.Sample(payload =>
        {
            payload["alertId"] = Guid.CreateVersion7().ToString();
            var entry = AuditEntry.FromEvent(Guid.CreateVersion7(), "carebridge.monitoring.alert-raised", 1, Synthetic.Now, null, payload.ToJsonString());
            if (entry.Value is not AuditEntry read)
            {
                return; // duplicate keys after a rename, or a payload over the limit: refused, not hashed
            }

            var id = Guid.CreateVersion7();
            var first = AuditRecord.Append(read, ChainHead.Genesis, id, Synthetic.Now);
            var second = AuditRecord.Append(read, ChainHead.Genesis, id, Synthetic.Now);
            first.Hash.ShouldBe(second.Hash);
            AuditRecordHash.Compute(first).ShouldBe(first.Hash);
        }, iter: 100);

    private static Gen<JsonNode?> Nest(Gen<JsonNode?> inner) =>
        Gen.Frequency<JsonNode?>(
            (4, Leaf),
            (1, inner.List[0, 3].Select(items => (JsonNode?)new JsonArray([.. items.Select(item => item?.DeepClone())]))),
            (1, ObjectOf(inner)));

    private static Gen<JsonNode?> ObjectOf(Gen<JsonNode?> value) =>
        Gen.Select(Gen.Int[0, Keys.Length - 1], value).List[0, 6].Select(members =>
        {
            var node = new JsonObject();
            foreach (var (key, member) in members)
            {
                node[Keys[key]] = member?.DeepClone();
            }

            return (JsonNode?)node;
        });

    private static JsonObject Reversed(JsonObject node)
    {
        var reversed = new JsonObject();
        foreach (var (key, value) in node.Reverse())
        {
            reversed[key] = value is JsonObject child ? Reversed(child) : value?.DeepClone();
        }

        return reversed;
    }
}
