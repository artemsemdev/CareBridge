using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Audit.Api.Features.RecordEvents;
using Audit.Domain.Records;
using Audit.Integration.Tests.Infrastructure;
using CareBridge.BuildingBlocks.Contracts;
using CareBridge.BuildingBlocks.Testing.AcceptanceCases;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;

namespace Audit.Integration.Tests.AcceptanceCases;

/// <summary>A case of <c>audit/audit-event-handler</c>, read for v2: its <c>v2</c> block.</summary>
public sealed class AuditHandlerCase : AcceptanceCase
{
    public AuditHandlerV2 V2 { get; set; } = new();
}

/// <summary>The v2 restatement of a handler case: v2 events, how often each is delivered, and what must hold for each.</summary>
public sealed class AuditHandlerV2
{
    public IReadOnlyList<HandledEvent> Events { get; set; } = [];

    public int Times { get; set; } = 1;

    public Dictionary<string, JsonElement> Then { get; set; } = [];
}

/// <summary>A v2 integration event as a producer's outbox sends it: its id (the message id), contract type and JSON.</summary>
public sealed class HandledEvent
{
    public Guid EventId { get; set; }

    public string Type { get; set; } = string.Empty;

    public JsonElement Data { get; set; }
}

/// <summary>
/// The 7 legacy <c>AuditEventHandler</c> tests (test strategy §9), ported as the catalog <c>audit/audit-event-handler</c>
/// and run here end to end: every case's <c>v2</c> events go onto their topics in the Service Bus emulator, the running
/// API consumes them from its <c>audit</c> subscriptions, and the records are checked in the store and through the API.
/// </summary>
[Collection(AuditIntegrationTestGroup.Name)]
public sealed class AuditEventHandlerAcceptanceCasesTests(AuditIntegrationFixture fixture)
{
    public const string Catalog = "audit/audit-event-handler";

    public static TheoryData<CatalogCase<AuditHandlerCase>> Cases =>
        AcceptanceCaseCatalog.TheoryData<AuditHandlerCase>(Catalog);

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public void Catalog_HoldsTheSevenLegacyTests() =>
        Cases.Count.ShouldBe(7);

    [Fact]
    public void AllTypesCase_CoversEveryAuditedEventType() =>
        AcceptanceCaseCatalog.Load<AuditHandlerCase>(Catalog)["AH-03"].V2.Events.Select(e => e.Type)
            .ShouldBe(AuditedEvents.Types.Select(type => IntegrationEventDescriptor.For(type).Type), ignoreOrder: true);

    [IntegrationTheory]
    [MemberData(nameof(Cases))]
    public async Task HandlerCase_EveryDeliveredEventIsAuditedOnce(CatalogCase<AuditHandlerCase> testCase)
    {
        var v2 = testCase.Case.V2;
        v2.Events.ShouldNotBeEmpty();
        v2.Then.ShouldNotBeEmpty();

        foreach (var integrationEvent in v2.Events)
        {
            var type = AuditedEvents.Types.Single(candidate => IntegrationEventDescriptor.For(candidate).Type == integrationEvent.Type);
            for (var delivery = 0; delivery < v2.Times; delivery++)
            {
                await fixture.SendJsonAsync(type, integrationEvent.Data.GetRawText(), integrationEvent.EventId);
            }
        }

        var records = new List<AuditRecord>();
        foreach (var integrationEvent in v2.Events)
        {
            records.Add(await fixture.WaitForRecordAsync(integrationEvent.EventId));
        }

        if (v2.Times > 1)
        {
            // Give a redelivery the time to be (not) audited: the first copy is in, the copies came after it.
            await Task.Delay(TimeSpan.FromSeconds(3), CancellationToken);
        }

        foreach (var record in records)
        {
            await ShouldHoldAsync(record, v2.Then);
        }

        if (v2.Then.TryGetValue("distinctEventTypes", out var distinct))
        {
            records.Select(record => record.EventType).Distinct().Count().ShouldBe(distinct.GetInt32());
        }
    }

    private async Task ShouldHoldAsync(AuditRecord record, Dictionary<string, JsonElement> then)
    {
        foreach (var (field, expected) in then)
        {
            switch (field)
            {
                case "recordsPerEvent":
                    (await fixture.CountRecordsAsync([record.EventId])).ShouldBe(expected.GetInt32(), "records of the event");
                    break;
                case "eventType":
                    record.EventType.ShouldBe(expected.GetString());
                    break;
                case "caseId":
                    record.CaseId.ShouldBe(expected.GetGuid());
                    break;
                case "actorId":
                    record.ActorUserId.ShouldBe(expected.ValueKind == JsonValueKind.Null ? null : expected.GetGuid());
                    break;
                case "payloadContains":
                    foreach (var text in expected.EnumerateArray())
                    {
                        record.Payload.ShouldContain(text.GetString()!);
                    }

                    break;
                case "listItemOmitsPayload":
                    var item = await ListItemAsync(record);
                    item.TryGetProperty("payload", out _).ShouldBe(!expected.GetBoolean(), "the list item leaves the payload out");
                    break;
                case "detailPayloadContains":
                    var payload = (await DetailAsync(record)).GetProperty("payload").GetRawText();
                    foreach (var text in expected.EnumerateArray())
                    {
                        payload.ShouldContain(text.GetString()!);
                    }

                    break;
                case "distinctEventTypes":
                    break;
                default:
                    throw new InvalidOperationException($"Unknown v2 expectation '{field}'.");
            }
        }
    }

    private async Task<JsonElement> ListItemAsync(AuditRecord record)
    {
        using var omar = fixture.CreateClient(Personas.Omar);
        using var response = await omar.GetAsync($"/api/v1/audit-records?caseId={record.CaseId}&pageSize=100", CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var page = await response.Content.ReadFromJsonAsync<JsonElement>(CancellationToken);
        return page.GetProperty("items").EnumerateArray().Single(item => item.GetProperty("id").GetGuid() == record.Id);
    }

    private async Task<JsonElement> DetailAsync(AuditRecord record)
    {
        using var omar = fixture.CreateClient(Personas.Omar);
        using var response = await omar.GetAsync($"/api/v1/audit-records/{record.Id}", CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await response.Content.ReadFromJsonAsync<JsonElement>(CancellationToken);
    }
}
