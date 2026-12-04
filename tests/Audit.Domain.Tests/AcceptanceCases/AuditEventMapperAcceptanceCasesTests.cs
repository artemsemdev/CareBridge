using System.Globalization;
using System.Text.Json;
using Audit.Domain.Chain;
using Audit.Domain.Records;
using Audit.Domain.Tests.Support;
using CareBridge.BuildingBlocks.Testing.AcceptanceCases;

namespace Audit.Domain.Tests.AcceptanceCases;

/// <summary>A case of <c>audit/audit-event-mapper</c>, read for v2: its <c>v2</c> block.</summary>
public sealed class AuditMapperCase : AcceptanceCase
{
    public AuditMapperV2 V2 { get; set; } = new();
}

/// <summary>The v2 restatement of a mapper case: v2 events and the fields every audit entry must have.</summary>
public sealed class AuditMapperV2
{
    public IReadOnlyList<V2Event> Events { get; set; } = [];

    public Dictionary<string, JsonElement> Then { get; set; } = [];
}

/// <summary>A v2 integration event as the bus delivers it: the contract type, its JSON, and the envelope's time and trace.</summary>
public sealed class V2Event
{
    public string Type { get; set; } = string.Empty;

    public int Version { get; set; } = 1;

    public JsonElement Data { get; set; }

    public DateTimeOffset? OccurredAt { get; set; }

    public string? TraceParent { get; set; }
}

/// <summary>
/// The 19 legacy <c>AuditEventMapper</c> tests (test strategy §9), ported as the catalog <c>audit/audit-event-mapper</c>
/// and run here against the v2 domain: every case's <c>v2</c> events through <see cref="AuditEntry.FromEvent"/>, and
/// every field its <c>v2.then</c> names. The legacy <c>given</c> and <c>then</c> stay in the catalog as the record of what
/// the v0.6 mapper did; its runner went with it at the #89 cutover.
/// </summary>
public sealed class AuditEventMapperAcceptanceCasesTests
{
    public const string Catalog = "audit/audit-event-mapper";

    private static readonly DateTimeOffset DefaultOccurredAt = new(2026, 1, 15, 9, 30, 0, TimeSpan.Zero);

    public static TheoryData<CatalogCase<AuditMapperCase>> Cases =>
        AcceptanceCaseCatalog.TheoryData<AuditMapperCase>(Catalog, includeSuperseded: true);

    [Fact]
    public void Catalog_HoldsTheNineteenLegacyTests() =>
        Cases.Count.ShouldBe(19);

    [Fact]
    public void AllTypesCase_CoversEveryV2EventType()
    {
        var types = AcceptanceCaseCatalog.Load<AuditMapperCase>(Catalog)["AM-19"].V2.Events.Select(e => e.Type).Distinct().Count();

        types.ShouldBe(21, "one of each v2 integration event type (#40) and the access event (#85)");
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void MapperCase_EveryV2EventBecomesAnEntryWithTheExpectedFields(CatalogCase<AuditMapperCase> testCase)
    {
        var v2 = testCase.Case.V2;
        v2.Events.ShouldNotBeEmpty();
        v2.Then.ShouldNotBeEmpty();

        foreach (var integrationEvent in v2.Events)
        {
            var entry = AuditEntry.FromEvent(
                Guid.CreateVersion7(),
                integrationEvent.Type,
                integrationEvent.Version,
                integrationEvent.OccurredAt ?? DefaultOccurredAt,
                integrationEvent.TraceParent,
                integrationEvent.Data.GetRawText()).ShouldSucceed();

            foreach (var (field, expected) in v2.Then)
            {
                Check(entry, integrationEvent, field, expected);
            }
        }
    }

    private static void Check(AuditEntry entry, V2Event integrationEvent, string field, JsonElement expected)
    {
        switch (field)
        {
            case "eventType": entry.EventType.ShouldBe(expected.GetString()); break;
            case "source": entry.Source.ShouldBe(expected.GetString()); break;
            case "subjectType": entry.SubjectType.ShouldBe(expected.GetString()); break;
            case "subjectId": entry.SubjectId.ShouldBe(expected.GetGuid()); break;
            case "caseId": entry.CaseId.ShouldBe(NullableGuid(expected)); break;
            case "actorId": entry.ActorUserId.ShouldBe(NullableGuid(expected)); break;
            case "traceId": entry.TraceId.ShouldBe(expected.GetString()); break;
            case "occurredAt":
                entry.OccurredAt.ShouldBe(DateTimeOffset.Parse(expected.GetString()!, CultureInfo.InvariantCulture));
                break;
            case "payloadContains":
                expected.EnumerateArray().ToList().ForEach(text => entry.Payload.ShouldContain(text.GetString()!));
                break;
            case "payloadExcludes":
                expected.EnumerateArray().ToList().ForEach(text => entry.Payload.ShouldNotContain(text.GetString()!));
                break;
            case "payloadIsTheEvent":
                entry.Payload.ShouldBe(CanonicalJson.Canonicalize(integrationEvent.Data));
                break;
            case "eventTypeExcludes":
                expected.EnumerateArray().ToList().ForEach(text => entry.EventType.ShouldNotContain(text.GetString()!));
                break;
            case "notEmpty":
                foreach (var name in expected.EnumerateArray().Select(name => name.GetString()))
                {
                    var empty = name switch
                    {
                        "eventType" => string.IsNullOrEmpty(entry.EventType),
                        "source" => string.IsNullOrEmpty(entry.Source),
                        "subjectType" => string.IsNullOrEmpty(entry.SubjectType),
                        "subjectId" => entry.SubjectId == Guid.Empty,
                        "caseId" => entry.CaseId is null || entry.CaseId == Guid.Empty,
                        _ => throw new ShouldAssertException($"Unknown field '{name}' in notEmpty."),
                    };
                    empty.ShouldBeFalse($"{name} of {integrationEvent.Type}");
                }

                break;
            default:
                throw new ShouldAssertException($"Unknown field '{field}' in v2.then.");
        }
    }

    private static Guid? NullableGuid(JsonElement value) =>
        value.ValueKind == JsonValueKind.Null ? null : value.GetGuid();
}
