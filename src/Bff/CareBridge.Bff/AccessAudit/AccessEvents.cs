using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Azure.Messaging.ServiceBus;
using CareBridge.BuildingBlocks.Contracts;

namespace CareBridge.Bff.AccessAudit;

/// <summary>
/// The wire identity of the audit context's <c>PatientRecordAccessed</c> v1 (<c>Audit.Contracts</c>), which the BFF
/// publishes (#85). The BFF may not reference a context's Contracts project (tests/Architecture.Tests), so the names are
/// written here, as for the live updates' topics, and <c>tests/Bff.Tests</c> checks them and the body against the
/// contract.
/// </summary>
internal static class PatientRecordAccessedContract
{
    /// <summary>The CloudEvents type.</summary>
    public const string Type = "carebridge.audit.patient-record-accessed";

    /// <summary>The payload version.</summary>
    public const int Version = 1;

    /// <summary>The CloudEvents source: the context that owns the contract, as for every event.</summary>
    public const string Source = "/carebridge/audit";

    /// <summary>The topic, which is also the message's <c>Subject</c> (the versioned message type alias).</summary>
    public const string Topic = "carebridge.audit.patient-record-accessed.v1";
}

/// <summary>
/// The application properties of a published event on Service Bus, as the messaging building block's outbox writes them
/// (docs/developer/messaging.md §9): the CloudEvents attributes with the AMQP binding's <c>cloudEvents:</c> prefix, and
/// Wolverine's <c>parent-id</c> with the W3C <c>traceparent</c>. The audit consumer reads the time and the trace from them.
/// </summary>
internal static class CloudEventApplicationProperties
{
    /// <summary>CloudEvents <c>specversion</c>.</summary>
    public const string SpecVersion = "cloudEvents:specversion";

    /// <summary>CloudEvents <c>type</c>.</summary>
    public const string Type = "cloudEvents:type";

    /// <summary>CloudEvents <c>source</c>.</summary>
    public const string Source = "cloudEvents:source";

    /// <summary>CloudEvents extension <c>dataversion</c>.</summary>
    public const string DataVersion = "cloudEvents:dataversion";

    /// <summary>CloudEvents <c>time</c>, ISO 8601 in UTC.</summary>
    public const string Time = "cloudEvents:time";

    /// <summary>Wolverine's header for the producer's W3C <c>traceparent</c>.</summary>
    public const string ParentId = "parent-id";
}

/// <summary>
/// The body of <c>PatientRecordAccessed</c> v1: the contract's fields, serialized with
/// <see cref="IntegrationEventJson.Options"/> exactly as the contract is (camelCase).
/// </summary>
/// <param name="CaseId">The case that was read.</param>
/// <param name="AccessedByUserId">The reader: <c>SubjectUserIds.FromSubject(sub)</c>.</param>
/// <param name="RouteKey">The audited route's key (<see cref="AuditedRoute.RouteKey"/>).</param>
/// <param name="PurposeCode">The purpose (<see cref="AccessPurposes"/>).</param>
/// <param name="AccessedAt">When the read was answered.</param>
internal sealed record PatientRecordAccessedBody(
    Guid CaseId,
    Guid AccessedByUserId,
    string RouteKey,
    string PurposeCode,
    DateTimeOffset AccessedAt);

/// <summary>One access event to publish: its id (the message id, the audit log's de-duplication key), body and trace.</summary>
/// <param name="EventId">The event id, time-ordered.</param>
/// <param name="Body">The body.</param>
/// <param name="TraceParent">The W3C <c>traceparent</c> of the read, if it was traced.</param>
internal sealed record AccessEvent(Guid EventId, PatientRecordAccessedBody Body, string? TraceParent)
{
    /// <summary>Builds the Service Bus message, in the wire format of the messaging building block's outbox.</summary>
    /// <returns>The message.</returns>
    public ServiceBusMessage ToServiceBusMessage()
    {
        var message = new ServiceBusMessage(BinaryData.FromBytes(JsonSerializer.SerializeToUtf8Bytes(Body, IntegrationEventJson.Options)))
        {
            MessageId = EventId.ToString(),
            Subject = PatientRecordAccessedContract.Topic,
            ContentType = IntegrationEventJson.ContentType,
        };

        var properties = message.ApplicationProperties;
        properties[CloudEventApplicationProperties.SpecVersion] = IntegrationEventEnvelope.CloudEventsSpecVersion;
        properties[CloudEventApplicationProperties.Type] = PatientRecordAccessedContract.Type;
        properties[CloudEventApplicationProperties.Source] = PatientRecordAccessedContract.Source;
        properties[CloudEventApplicationProperties.DataVersion] = PatientRecordAccessedContract.Version.ToString(CultureInfo.InvariantCulture);
        properties[CloudEventApplicationProperties.Time] = Body.AccessedAt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
        if (TraceParent is not null && ActivityContext.TryParse(TraceParent, null, out var trace))
        {
            properties[CloudEventApplicationProperties.ParentId] = TraceParent;
            message.CorrelationId = trace.TraceId.ToString();
        }

        return message;
    }
}
