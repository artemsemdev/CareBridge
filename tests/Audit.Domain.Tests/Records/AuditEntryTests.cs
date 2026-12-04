using Audit.Domain.Records;
using Audit.Domain.Tests.Support;

namespace Audit.Domain.Tests.Records;

/// <summary>How an integration event becomes an audit entry, and which events cannot.</summary>
public sealed class AuditEntryTests
{
    private static readonly Guid EventId = Guid.Parse("019a8f3e-5f10-7c22-8b11-2a4c6e8f0b14");

    [Fact]
    public void FromEvent_ReadsTypeSourceSubjectCaseTraceAndTime()
    {
        const string payload = """{ "caseId": "019a8f3d-1e2f-7a30-9c4d-5e6f7a8b9c0d", "alertId": "019a8f3e-5f10-7c22-8b11-2a4c6e8f0b13", "severity": "critical" }""";

        var entry = AuditEntry.FromEvent(EventId, "carebridge.monitoring.alert-raised", 1, Synthetic.Now.AddTicks(7), Synthetic.TraceParent, payload).ShouldSucceed();

        entry.ShouldSatisfyAllConditions(
            () => entry.EventId.ShouldBe(EventId),
            () => entry.EventType.ShouldBe("carebridge.monitoring.alert-raised"),
            () => entry.EventVersion.ShouldBe(1),
            () => entry.Source.ShouldBe("monitoring"),
            () => entry.SubjectType.ShouldBe("alert"),
            () => entry.SubjectId.ShouldBe(Guid.Parse("019a8f3e-5f10-7c22-8b11-2a4c6e8f0b13")),
            () => entry.CaseId.ShouldBe(Guid.Parse("019a8f3d-1e2f-7a30-9c4d-5e6f7a8b9c0d")),
            () => entry.ActorUserId.ShouldBeNull(),
            () => entry.TraceId.ShouldBe("4bf92f3577b34da6a3ce929d0e0e4736"),
            () => entry.OccurredAt.ShouldBe(Synthetic.Now, "microsecond precision, as PostgreSQL stores it"),
            () => entry.Payload.ShouldBe("""{"alertId":"019a8f3e-5f10-7c22-8b11-2a4c6e8f0b13","caseId":"019a8f3d-1e2f-7a30-9c4d-5e6f7a8b9c0d","severity":"critical"}"""));
    }

    [Theory]
    [InlineData("carebridge.care-management.case-opened", """{"caseId":"019a8f3d-1e2f-7a30-9c4d-5e6f7a8b9c0d"}""", "case")]
    [InlineData("carebridge.care-management.case-status-changed", """{"caseId":"019a8f3d-1e2f-7a30-9c4d-5e6f7a8b9c0d"}""", "case")]
    [InlineData("carebridge.care-management.care-plan-activated", """{"carePlanId":"019a8f3d-1e2f-7a30-9c4d-5e6f7a8b9c0e","caseId":"019a8f3d-1e2f-7a30-9c4d-5e6f7a8b9c0d"}""", "care-plan")]
    [InlineData("carebridge.care-management.milestone-completed", """{"carePlanId":"019a8f3d-1e2f-7a30-9c4d-5e6f7a8b9c0e","milestoneId":"019a8f3d-1e2f-7a30-9c4d-5e6f7a8b9c0f"}""", "milestone")]
    [InlineData("carebridge.notifications.notification-sent", """{"notificationId":"019a8f3d-1e2f-7a30-9c4d-5e6f7a8b9c0e","alertId":"019a8f3d-1e2f-7a30-9c4d-5e6f7a8b9c0f"}""", "notification")]
    [InlineData("carebridge.monitoring.observation-recorded", """{"caseId":"019a8f3d-1e2f-7a30-9c4d-5e6f7a8b9c0d","observationId":"019a8f3d-1e2f-7a30-9c4d-5e6f7a8b9c0f"}""", "observation")]
    public void FromEvent_SubjectIsTheAggregateTheEventIsNamedAfter(string eventType, string payload, string subjectType)
    {
        var entry = AuditEntry.FromEvent(EventId, eventType, 1, Synthetic.Now, null, payload).ShouldSucceed();

        entry.SubjectType.ShouldBe(subjectType);
    }

    [Fact]
    public void FromEvent_EventNotNamedAfterItsAggregate_FallsBackToTheFirstId()
    {
        var entry = AuditEntry.FromEvent(EventId, "carebridge.coordination.reminder-due", 1, Synthetic.Now, null,
            """{"completedByUserId":"019a8f3d-1e2f-7a30-9c4d-5e6f7a8b9c01","appointmentId":"019a8f3d-1e2f-7a30-9c4d-5e6f7a8b9c02"}""").ShouldSucceed();

        entry.SubjectType.ShouldBe("appointment", "an actor is never the subject");
        entry.ActorUserId.ShouldBe(Guid.Parse("019a8f3d-1e2f-7a30-9c4d-5e6f7a8b9c01"));
    }

    [Fact]
    public void FromEvent_ActorIsTheUserOfAByUserIdField()
    {
        var actor = Guid.CreateVersion7();

        Synthetic.TaskCompleted(actor).ActorUserId.ShouldBe(actor);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("garbage")]
    [InlineData("00-00000000000000000000000000000000-00f067aa0ba902b7-01")]
    public void FromEvent_WithoutAValidTraceParent_HasNoTraceId(string? traceParent) =>
        AuditEntry.FromEvent(EventId, "carebridge.care-management.case-opened", 1, Synthetic.Now, traceParent,
            """{"caseId":"019a8f3d-1e2f-7a30-9c4d-5e6f7a8b9c0d"}""").ShouldSucceed().TraceId.ShouldBeNull();

    [Fact]
    public void FromEvent_NullCaseId_IsNoCase() =>
        AuditEntry.FromEvent(EventId, "carebridge.notifications.notification-sent", 1, Synthetic.Now, null,
            """{"notificationId":"019a8f3d-1e2f-7a30-9c4d-5e6f7a8b9c0e","caseId":null}""").ShouldSucceed().CaseId.ShouldBeNull();

    [Theory]
    [InlineData("00000000-0000-0000-0000-000000000000", "carebridge.care-management.case-opened", 1, """{"caseId":"019a8f3d-1e2f-7a30-9c4d-5e6f7a8b9c0d"}""", "eventId")]
    [InlineData("019a8f3e-5f10-7c22-8b11-2a4c6e8f0b14", null, 1, """{"caseId":"019a8f3d-1e2f-7a30-9c4d-5e6f7a8b9c0d"}""", "eventType")]
    [InlineData("019a8f3e-5f10-7c22-8b11-2a4c6e8f0b14", "CaseCreated", 1, """{"caseId":"019a8f3d-1e2f-7a30-9c4d-5e6f7a8b9c0d"}""", "eventType")]
    [InlineData("019a8f3e-5f10-7c22-8b11-2a4c6e8f0b14", "carebridge.Care.case-opened", 1, """{"caseId":"019a8f3d-1e2f-7a30-9c4d-5e6f7a8b9c0d"}""", "eventType")]
    [InlineData("019a8f3e-5f10-7c22-8b11-2a4c6e8f0b14", "carebridge.care-management.case-opened", 0, """{"caseId":"019a8f3d-1e2f-7a30-9c4d-5e6f7a8b9c0d"}""", "eventVersion")]
    [InlineData("019a8f3e-5f10-7c22-8b11-2a4c6e8f0b14", "carebridge.care-management.case-opened", 1, "not json", "payload")]
    [InlineData("019a8f3e-5f10-7c22-8b11-2a4c6e8f0b14", "carebridge.care-management.case-opened", 1, null, "payload")]
    [InlineData("019a8f3e-5f10-7c22-8b11-2a4c6e8f0b14", "carebridge.care-management.case-opened", 1, "[1,2]", "payload")]
    [InlineData("019a8f3e-5f10-7c22-8b11-2a4c6e8f0b14", "carebridge.care-management.case-opened", 1, """{"caseId":"019a8f3d-1e2f-7a30-9c4d-5e6f7a8b9c0d","caseId":"019a8f3d-1e2f-7a30-9c4d-5e6f7a8b9c0e"}""", "payload")]
    [InlineData("019a8f3e-5f10-7c22-8b11-2a4c6e8f0b14", "carebridge.care-management.case-opened", 1, """{"status":"open"}""", "payload")]
    [InlineData("019a8f3e-5f10-7c22-8b11-2a4c6e8f0b14", "carebridge.care-management.case-opened", 1, """{"caseId":"00000000-0000-0000-0000-000000000000"}""", "payload")]
    [InlineData("019a8f3e-5f10-7c22-8b11-2a4c6e8f0b14", "carebridge.monitoring.alert-raised", 1, """{"alertId":"019a8f3d-1e2f-7a30-9c4d-5e6f7a8b9c0d","caseId":"not-a-uuid"}""", "payload")]
    public void FromEvent_InvalidInput_FailsOnTheField(string eventId, string? eventType, int version, string? payload, string field) =>
        AuditEntry.FromEvent(Guid.Parse(eventId), eventType, version, Synthetic.Now, null, payload).ShouldFailOn(field);

    [Fact]
    public void FromEvent_PayloadOverTheLimit_Fails()
    {
        var payload = $$"""{"caseId":"019a8f3d-1e2f-7a30-9c4d-5e6f7a8b9c0d","padding":"{{new string('x', AuditEntry.MaxPayloadLength)}}"}""";

        AuditEntry.FromEvent(EventId, "carebridge.care-management.case-opened", 1, Synthetic.Now, null, payload).ShouldFailOn("payload");
    }

    [Theory]
    [InlineData("carebridge.monitoring.alert-raised", true)]
    [InlineData("carebridge.care-management.care-plan-activated", true)]
    [InlineData("AlertRaised", false)]
    [InlineData("carebridge.monitoring", false)]
    [InlineData("carebridge.monitoring.alert-raised.v1", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsEventType_AcceptsContractNamesOnly(string? eventType, bool expected) =>
        AuditEntry.IsEventType(eventType).ShouldBe(expected);
}
