using System.Text.Json;
using Audit.Api.Features.RecordEvents;
using Audit.Api.Tests.Infrastructure;
using CareBridge.BuildingBlocks.Contracts;
using CareBridge.BuildingBlocks.Messaging;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CaseOpened = CareManagement.Contracts.CaseOpened;
using PatientRecordAccessed = Audit.Contracts.PatientRecordAccessed;
using TaskCompleted = Coordination.Contracts.TaskCompleted;

namespace Audit.Api.Tests.Features;

/// <summary>
/// The audit consumer through the real host and database, connected as the append-only runtime login: one record per
/// event of every audited type, with its type, source, subject, case, actor and payload, chained to the record before it.
/// </summary>
[Collection(AuditApiTestGroup.Name)]
public sealed class AuditConsumerTests(AuditApiFactory factory)
{
    public static TheoryData<string> AuditedEventTypes =>
        [.. AuditedEvents.Types.Select(type => type.AssemblyQualifiedName!)];

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationTheory]
    [MemberData(nameof(AuditedEventTypes))]
    public async Task EveryAuditedEventType_AppendsOneRecord_WithItsTypeSourceSubjectAndCase(string typeName)
    {
        using var ava = factory.CreateClient(Personas.Ava);
        var type = Type.GetType(typeName, throwOnError: true)!;
        var descriptor = IntegrationEventDescriptor.For(type);
        var caseId = Guid.CreateVersion7();
        var integrationEvent = SyntheticEvents.Create(type, caseId);

        await AuditApi.InvokeAsync(factory, integrationEvent);

        var summary = (await AuditApi.OfCaseAsync(ava, caseId)).ShouldHaveSingleItem();
        summary.EventType.ShouldBe(descriptor.Type);
        summary.EventVersion.ShouldBe(descriptor.Version);
        summary.Source.ShouldBe(descriptor.Context);
        summary.CaseId.ShouldBe(caseId);
        summary.SubjectId.ShouldNotBe(Guid.Empty);
        summary.SubjectType.ShouldNotBeNullOrWhiteSpace();
        summary.EventId.ShouldNotBe(Guid.Empty);

        var record = await AuditApi.GetAsync(ava, summary.Id);
        var payload = JsonSerializer.Serialize(integrationEvent, type, IntegrationEventJson.Options);
        JsonElement.DeepEquals(record.Payload, JsonElement.Parse(payload)).ShouldBeTrue("the payload is the event's contract JSON");
        record.Hash.Length.ShouldBe(64);
        record.PreviousHash.Length.ShouldBe(64);
    }

    [IntegrationFact]
    public async Task CaseOpened_IsAboutTheCase_WithNoActor()
    {
        using var ava = factory.CreateClient(Personas.Ava);
        var caseId = Guid.CreateVersion7();

        await AuditApi.InvokeAsync(factory, SyntheticEvents.Create<CaseOpened>(caseId));

        var record = (await AuditApi.OfCaseAsync(ava, caseId)).ShouldHaveSingleItem();
        record.SubjectType.ShouldBe("case");
        record.SubjectId.ShouldBe(caseId);
        record.ActorId.ShouldBeNull("the system opened nothing on behalf of a user the event names");
    }

    [IntegrationFact]
    public async Task TaskCompleted_RecordsTheCompletingUserAsTheActor()
    {
        using var ava = factory.CreateClient(Personas.Ava);
        var caseId = Guid.CreateVersion7();
        var actor = Guid.CreateVersion7();
        var completed = SyntheticEvents.Create<TaskCompleted>(caseId, actor);

        await AuditApi.InvokeAsync(factory, completed);

        var record = (await AuditApi.OfCaseAsync(ava, caseId)).ShouldHaveSingleItem();
        record.ActorId.ShouldBe(actor);
        record.SubjectType.ShouldBe("task");
        record.SubjectId.ShouldBe(completed.TaskId);
        (await AuditApi.ListAsync(ava, $"actorId={actor}")).Items.ShouldHaveSingleItem().Id.ShouldBe(record.Id);
    }

    [IntegrationFact]
    public async Task PatientRecordAccessed_IsAboutTheCase_WithTheReaderAsTheActor()
    {
        // The BFF's access event (#85): Ava finds who read a case by the case, the actor and the event type.
        using var ava = factory.CreateClient(Personas.Ava);
        var caseId = Guid.CreateVersion7();
        var reader = Guid.CreateVersion7();
        var accessed = new PatientRecordAccessed(caseId, reader, "/api/care-management/v1/cases/{caseId}", "treatment", SyntheticEvents.Instant);

        await AuditApi.InvokeAsync(factory, accessed);

        var record = (await AuditApi.OfCaseAsync(ava, caseId)).ShouldHaveSingleItem();
        record.EventType.ShouldBe("carebridge.audit.patient-record-accessed");
        record.Source.ShouldBe("audit");
        record.SubjectType.ShouldBe("case");
        record.SubjectId.ShouldBe(caseId);
        record.ActorId.ShouldBe(reader);
        (await AuditApi.ListAsync(ava, $"actorId={reader}&eventType=carebridge.audit.patient-record-accessed")).Items
            .ShouldHaveSingleItem().Id.ShouldBe(record.Id);
        var payload = (await AuditApi.GetAsync(ava, record.Id)).Payload;
        payload.GetProperty("routeKey").GetString().ShouldBe("/api/care-management/v1/cases/{caseId}");
        payload.GetProperty("purposeCode").GetString().ShouldBe("treatment");
    }

    [IntegrationFact]
    public async Task ConsecutiveEvents_AreChained_EachToTheRecordBeforeIt()
    {
        using var ava = factory.CreateClient(Personas.Ava);
        var caseId = Guid.CreateVersion7();

        await AuditApi.InvokeAsync(factory, SyntheticEvents.Create<CaseOpened>(caseId));
        await AuditApi.InvokeAsync(factory, SyntheticEvents.Create<TaskCompleted>(caseId));

        var newestFirst = await AuditApi.OfCaseAsync(ava, caseId);
        newestFirst.Count.ShouldBe(2);
        var first = await AuditApi.GetAsync(ava, newestFirst[1].Id);
        var second = await AuditApi.GetAsync(ava, newestFirst[0].Id);
        second.Sequence.ShouldBeGreaterThan(first.Sequence);
        if (second.Sequence == first.Sequence + 1)
        {
            second.PreviousHash.ShouldBe(first.Hash);
        }
    }

    [IntegrationFact]
    public async Task EventWithoutItsAggregate_IsRefusedAsNonTransient_AndAppendsNothing()
    {
        using var ava = factory.CreateClient(Personas.Ava);

        // A case-opened event for the empty uuid names no aggregate: it breaks the contract and can never be audited.
        var broken = new CaseOpened(Guid.Empty, DateOnly.FromDateTime(SyntheticEvents.Instant.UtcDateTime), SyntheticEvents.Instant);

        await Should.ThrowAsync<NonTransientMessageException>(() => AuditApi.InvokeAsync(factory, broken));

        (await AuditApi.ListAsync(ava, "eventType=carebridge.care-management.case-opened&pageSize=100")).Items
            .ShouldNotContain(record => record.SubjectId == Guid.Empty);
    }
}
