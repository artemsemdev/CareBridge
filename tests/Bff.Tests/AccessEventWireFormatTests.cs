using System.Text.Json;
using Audit.Contracts;
using CareBridge.Bff.AccessAudit;
using CareBridge.BuildingBlocks.Contracts;

namespace Bff.Tests;

/// <summary>
/// The access event on the wire (#85): the BFF writes the audit context's <see cref="PatientRecordAccessed"/> without
/// referencing <c>Audit.Contracts</c> (tests/Architecture.Tests), so this checks its names and body against the contract,
/// and the message against what the messaging building block's outbox sends and the audit consumer reads
/// (docs/developer/messaging.md §9).
/// </summary>
public sealed class AccessEventWireFormatTests
{
    private static readonly IntegrationEventDescriptor Contract = IntegrationEventDescriptor.For<PatientRecordAccessed>();

    private static readonly AccessEvent Sample = new(
        Guid.Parse("019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d00"),
        new PatientRecordAccessedBody(
            Guid.Parse("019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90"),
            Guid.Parse("019ae0d4-5c6a-8b21-9d3e-4f5a6b7c8d11"),
            "/api/care-management/v1/cases/{caseId}",
            AccessPurposes.Treatment,
            new DateTimeOffset(2026, 12, 4, 9, 30, 15, 123, TimeSpan.Zero)),
        "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01");

    [Fact]
    public void TheTopicTypeSourceAndVersion_AreTheContracts()
    {
        PatientRecordAccessedContract.Type.ShouldBe(Contract.Type);
        PatientRecordAccessedContract.Version.ShouldBe(Contract.Version);
        PatientRecordAccessedContract.Source.ShouldBe(Contract.Source);
        PatientRecordAccessedContract.Topic.ShouldBe(Contract.MessageTypeName);
    }

    [Fact]
    public void TheBody_IsTheContractsJson_FieldForField()
    {
        var message = Sample.ToServiceBusMessage();

        // The consumer deserializes the contract from the body with the contract wire format, and nothing is lost.
        var read = JsonSerializer.Deserialize<PatientRecordAccessed>(message.Body.ToString(), IntegrationEventJson.Options).ShouldNotBeNull();
        read.ShouldBe(new PatientRecordAccessed(
            Sample.Body.CaseId, Sample.Body.AccessedByUserId, Sample.Body.RouteKey, Sample.Body.PurposeCode, Sample.Body.AccessedAt));
        JsonElement.DeepEquals(
                JsonElement.Parse(message.Body.ToString()),
                JsonElement.Parse(JsonSerializer.Serialize(read, IntegrationEventJson.Options)))
            .ShouldBeTrue("the body has the contract's properties and no others");
    }

    [Fact]
    public void TheBodyRecord_HasTheContractsProperties()
    {
        typeof(PatientRecordAccessedBody).GetProperties().Select(property => (property.Name, property.PropertyType))
            .ShouldBe(typeof(PatientRecordAccessed).GetProperties().Select(property => (property.Name, property.PropertyType)), ignoreOrder: true);
    }

    [Fact]
    public void TheMessage_CarriesTheEnvelopeAsTheOutboxDoes()
    {
        var message = Sample.ToServiceBusMessage();

        message.MessageId.ShouldBe("019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d00", "the event id: the audit log's de-duplication key");
        message.Subject.ShouldBe("carebridge.audit.patient-record-accessed.v1", "Wolverine reads the message type from Subject");
        message.ContentType.ShouldBe("application/json");
        message.CorrelationId.ShouldBe("4bf92f3577b34da6a3ce929d0e0e4736");

        // The property names of CloudEventProperties in CareBridge.BuildingBlocks.Messaging and Wolverine's parent-id.
        message.ApplicationProperties.ShouldBe(
            new Dictionary<string, object>
            {
                ["cloudEvents:specversion"] = "1.0",
                ["cloudEvents:type"] = "carebridge.audit.patient-record-accessed",
                ["cloudEvents:source"] = "/carebridge/audit",
                ["cloudEvents:dataversion"] = "1",
                ["cloudEvents:time"] = "2026-12-04T09:30:15.1230000+00:00",
                ["parent-id"] = "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01",
            },
            ignoreOrder: true);
    }

    [Fact]
    public void AnUntracedRead_SendsNoTraceHeaders()
    {
        var message = (Sample with { TraceParent = null }).ToServiceBusMessage();

        message.ApplicationProperties.ShouldNotContainKey("parent-id");
        message.CorrelationId.ShouldBeNull();
    }

    [Fact]
    public void ThePurposeCodes_AreTheContractsCodeSet()
    {
        AccessPurposes.All.ShouldBe(["treatment", "operations", "unspecified"]);
    }

    [Theory]
    [InlineData(new[] { "CareCoordinator" }, "treatment")]
    [InlineData(new[] { "Clinician" }, "treatment")]
    [InlineData(new[] { "OpsManager" }, "operations")]
    [InlineData(new[] { "OpsManager", "Clinician" }, "treatment")]
    [InlineData(new[] { "Auditor" }, "unspecified")]
    [InlineData(new string[0], "unspecified")]
    public void ThePurpose_FollowsTheReadersRole(string[] roles, string purpose)
    {
        var user = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(
            roles.Select(role => new System.Security.Claims.Claim(CareBridge.Bff.BffClaimTypes.Roles, role)), "test"));

        AccessPurposes.For(user).ShouldBe(purpose);
    }
}
