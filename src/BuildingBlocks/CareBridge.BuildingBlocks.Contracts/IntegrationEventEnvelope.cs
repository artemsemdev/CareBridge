using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace CareBridge.BuildingBlocks.Contracts;

/// <summary>
/// A CloudEvents 1.0 envelope around an integration event: the message metadata plus the event payload in
/// <see cref="Data"/>. Serialized with <see cref="IntegrationEventJson.Options"/>, it is a structured-mode CloudEvent.
/// </summary>
/// <remarks>
/// <para>
/// On Azure Service Bus the messaging building block (#39) carries the same metadata as message properties
/// (binary mode): <see cref="Id"/> is the Service Bus <c>MessageId</c> and the inbox de-duplication key, and
/// <see cref="TraceParent"/> travels in the <c>parent-id</c> property (ADR-016). The mapping is documented in
/// <c>docs/architecture/event-contract-policy.md</c>.
/// </para>
/// <para>Create envelopes with <see cref="IntegrationEventEnvelope.Create{TEvent}"/>, which fills the type, version
/// and source from the event's <see cref="IntegrationEventAttribute"/>.</para>
/// </remarks>
/// <typeparam name="TEvent">The integration event type.</typeparam>
public sealed record IntegrationEventEnvelope<TEvent>
    where TEvent : class, IIntegrationEvent
{
    /// <summary>Gets the CloudEvents specification version, always <c>1.0</c>.</summary>
    [JsonPropertyName("specversion")]
    public string SpecVersion { get; init; } = IntegrationEventEnvelope.CloudEventsSpecVersion;

    /// <summary>Gets the unique event id (CloudEvents <c>id</c>), also the bus message id and inbox key.</summary>
    [JsonPropertyName("id")]
    public required Guid Id { get; init; }

    /// <summary>Gets the producing context (CloudEvents <c>source</c>), for example <c>/carebridge/care-management</c>.</summary>
    [JsonPropertyName("source")]
    public required string Source { get; init; }

    /// <summary>Gets the wire type name (CloudEvents <c>type</c>), for example <c>carebridge.care-management.case-opened</c>.</summary>
    [JsonPropertyName("type")]
    public required string Type { get; init; }

    /// <summary>Gets when the event occurred, in UTC (CloudEvents <c>time</c>).</summary>
    [JsonPropertyName("time")]
    public required DateTimeOffset Time { get; init; }

    /// <summary>
    /// Gets the identifier of the aggregate the event is about (CloudEvents <c>subject</c>), for example the case id.
    /// Never a name or any other PHI.
    /// </summary>
    [JsonPropertyName("subject")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Subject { get; init; }

    /// <summary>Gets the media type of <see cref="Data"/> (CloudEvents <c>datacontenttype</c>).</summary>
    [JsonPropertyName("datacontenttype")]
    public string DataContentType { get; init; } = IntegrationEventJson.ContentType;

    /// <summary>Gets the payload version (CloudEvents extension <c>dataversion</c>).</summary>
    [JsonPropertyName("dataversion")]
    public required int DataVersion { get; init; }

    /// <summary>
    /// Gets the W3C trace context of the producer (CloudEvents distributed tracing extension <c>traceparent</c>).
    /// </summary>
    [JsonPropertyName("traceparent")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TraceParent { get; init; }

    /// <summary>Gets the event payload (CloudEvents <c>data</c>).</summary>
    [JsonPropertyName("data")]
    public required TEvent Data { get; init; }
}

/// <summary>Creates <see cref="IntegrationEventEnvelope{TEvent}"/> instances.</summary>
public static partial class IntegrationEventEnvelope
{
    /// <summary>The CloudEvents specification version the envelope follows.</summary>
    public const string CloudEventsSpecVersion = "1.0";

    /// <summary>
    /// Wraps an integration event in an envelope. The type, version and source come from the event's
    /// <see cref="IntegrationEventAttribute"/>.
    /// </summary>
    /// <typeparam name="TEvent">The integration event type.</typeparam>
    /// <param name="data">The event payload.</param>
    /// <param name="time">When the event occurred. Stored in UTC.</param>
    /// <param name="subject">The identifier of the aggregate the event is about, for example the case id.</param>
    /// <param name="traceParent">The W3C <c>traceparent</c> of the producing activity, if any.</param>
    /// <param name="id">The event id. Defaults to a new time-ordered (version 7) GUID.</param>
    /// <returns>The envelope.</returns>
    /// <exception cref="ArgumentException">The subject, trace parent or id is malformed.</exception>
    /// <exception cref="InvalidOperationException">The event type does not declare a valid contract identity.</exception>
    public static IntegrationEventEnvelope<TEvent> Create<TEvent>(
        TEvent data,
        DateTimeOffset time,
        string? subject = null,
        string? traceParent = null,
        Guid? id = null)
        where TEvent : class, IIntegrationEvent
    {
        ArgumentNullException.ThrowIfNull(data);

        if (subject is not null && string.IsNullOrWhiteSpace(subject))
        {
            throw new ArgumentException("The subject must be an identifier, not empty or whitespace.", nameof(subject));
        }

        if (traceParent is not null && !IsValidTraceParent(traceParent))
        {
            throw new ArgumentException(
                $"\"{traceParent}\" is not a W3C traceparent (00-<32 hex trace id>-<16 hex span id>-<2 hex flags>).",
                nameof(traceParent));
        }

        if (id == Guid.Empty)
        {
            throw new ArgumentException("The event id must not be empty.", nameof(id));
        }

        var descriptor = IntegrationEventDescriptor.For(data.GetType());
        var utcTime = time.ToUniversalTime();

        return new IntegrationEventEnvelope<TEvent>
        {
            Id = id ?? Guid.CreateVersion7(utcTime),
            Source = descriptor.Source,
            Type = descriptor.Type,
            Time = utcTime,
            Subject = subject,
            DataVersion = descriptor.Version,
            TraceParent = traceParent,
            Data = data,
        };
    }

    /// <summary>
    /// Checks whether a value is a version-00 W3C <c>traceparent</c> with a non-zero trace id and span id.
    /// </summary>
    /// <param name="value">The value to check.</param>
    /// <returns><see langword="true"/> when the value is a valid <c>traceparent</c>.</returns>
    public static bool IsValidTraceParent(string? value) =>
        value is not null
        && TraceParentPattern().IsMatch(value)
        && value.AsSpan(3, 32).ContainsAnyExcept('0')
        && value.AsSpan(36, 16).ContainsAnyExcept('0');

    [GeneratedRegex("^00-[0-9a-f]{32}-[0-9a-f]{16}-[0-9a-f]{2}$", RegexOptions.CultureInvariant)]
    private static partial Regex TraceParentPattern();
}
