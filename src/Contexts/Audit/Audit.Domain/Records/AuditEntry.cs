using System.Text.Json;
using System.Text.RegularExpressions;
using Audit.Domain.Chain;
using Audit.Domain.Common;

namespace Audit.Domain.Records;

/// <summary>
/// What one integration event contributes to the audit log, before it is chained: its identity and time from the
/// envelope, and the subject, case and actor read from its payload. <see cref="AuditRecord.Append"/> turns it into a
/// record with a sequence number and hashes.
/// </summary>
/// <remarks>
/// <para>
/// <b>Generic by design.</b> Nothing here knows an event type. The audit consumer hands over every event as its
/// contract JSON (docs/architecture/event-contract-policy.md), and the entry reads what the naming conventions of the
/// contracts promise (section 5): the event is about the aggregate its name starts with (<c>alert-raised</c> names
/// <c>alertId</c>, <c>care-plan-activated</c> names <c>carePlanId</c>); <c>caseId</c> is the case; a
/// <c>&lt;role&gt;ByUserId</c> is the user who acted. A new event type is therefore audited without a change here.
/// </para>
/// <para>
/// <b>PHI.</b> The payload is the event's contract payload, which the contract tests' PHI guard keeps to identifiers,
/// codes, statuses and timestamps (section 4). The audit log stores nothing the bus did not carry.
/// </para>
/// </remarks>
public sealed partial record AuditEntry
{
    /// <summary>The longest event type the log stores; contract names are far shorter.</summary>
    public const int MaxEventTypeLength = 128;

    /// <summary>The longest subject type the log stores.</summary>
    public const int MaxSubjectTypeLength = 64;

    /// <summary>The largest payload the log stores, in characters of canonical JSON (events carry ids and codes only).</summary>
    public const int MaxPayloadLength = 32 * 1024;

    private const string ActorSuffix = "ByUserId";

    private AuditEntry(
        Guid eventId,
        string eventType,
        int eventVersion,
        string source,
        DateTimeOffset occurredAt,
        string subjectType,
        Guid subjectId,
        Guid? caseId,
        Guid? actorUserId,
        string? traceId,
        string payload)
    {
        EventId = eventId;
        EventType = eventType;
        EventVersion = eventVersion;
        Source = source;
        OccurredAt = occurredAt;
        SubjectType = subjectType;
        SubjectId = subjectId;
        CaseId = caseId;
        ActorUserId = actorUserId;
        TraceId = traceId;
        Payload = payload;
    }

    /// <summary>Gets the event id (CloudEvents <c>id</c>, the message id): unique in the log.</summary>
    public Guid EventId { get; }

    /// <summary>Gets the contract type name without the version, for example <c>carebridge.monitoring.alert-raised</c>.</summary>
    public string EventType { get; }

    /// <summary>Gets the payload version.</summary>
    public int EventVersion { get; }

    /// <summary>Gets the producing context, from the type name, for example <c>monitoring</c>.</summary>
    public string Source { get; }

    /// <summary>Gets when the event occurred (CloudEvents <c>time</c>), in UTC at microsecond precision.</summary>
    public DateTimeOffset OccurredAt { get; }

    /// <summary>Gets the kind of aggregate the event is about, in kebab case, for example <c>alert</c> or <c>care-plan</c>.</summary>
    public string SubjectType { get; }

    /// <summary>Gets the identifier of the aggregate the event is about.</summary>
    public Guid SubjectId { get; }

    /// <summary>Gets the case the event belongs to, when its payload names one.</summary>
    public Guid? CaseId { get; }

    /// <summary>Gets the user who acted, when the payload names one (a <c>…ByUserId</c> property).</summary>
    public Guid? ActorUserId { get; }

    /// <summary>Gets the W3C trace id of the producer's activity, when the message carried a valid <c>traceparent</c>.</summary>
    public string? TraceId { get; }

    /// <summary>Gets the payload in canonical JSON (<see cref="CanonicalJson"/>).</summary>
    public string Payload { get; }

    /// <summary>Reads an audit entry from an integration event.</summary>
    /// <param name="eventId">The event id.</param>
    /// <param name="eventType">The contract type name, for example <c>carebridge.monitoring.alert-raised</c>.</param>
    /// <param name="eventVersion">The payload version.</param>
    /// <param name="occurredAt">When the event occurred.</param>
    /// <param name="traceParent">The producer's W3C <c>traceparent</c>, if any. A malformed value is ignored.</param>
    /// <param name="payloadJson">The event's payload as contract JSON: an object.</param>
    /// <returns>The entry, or why the event cannot be audited.</returns>
    public static Result<AuditEntry> FromEvent(
        Guid eventId,
        string? eventType,
        int eventVersion,
        DateTimeOffset occurredAt,
        string? traceParent,
        string? payloadJson)
    {
        if (eventId == Guid.Empty)
        {
            return Invalid("eventId", "must not be empty");
        }

        var typeMatch = EventTypePattern().Match(eventType ?? string.Empty);
        if (!typeMatch.Success || eventType!.Length > MaxEventTypeLength)
        {
            return Invalid("eventType", "must be a contract type name: carebridge.<context>.<event> in kebab case");
        }

        if (eventVersion < 1)
        {
            return Invalid("eventVersion", "must be 1 or more");
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(payloadJson ?? string.Empty);
        }
        catch (JsonException)
        {
            return Invalid("payload", "must be JSON");
        }

        using (document)
        {
            var payload = document.RootElement;
            if (payload.ValueKind != JsonValueKind.Object)
            {
                return Invalid("payload", "must be a JSON object");
            }

            string canonical;
            try
            {
                canonical = CanonicalJson.Canonicalize(payload);
            }
            catch (InvalidOperationException)
            {
                return Invalid("payload", "must not name a property twice");
            }

            if (canonical.Length > MaxPayloadLength)
            {
                return Invalid("payload", $"must be at most {MaxPayloadLength} characters of canonical JSON");
            }

            var eventName = typeMatch.Groups["event"].Value;
            if (FindSubject(payload, eventName) is not { } subject)
            {
                return Invalid("payload", "must name the aggregate the event is about (an <aggregate>Id property)");
            }

            Guid? caseId = null;
            if (payload.TryGetProperty("caseId", out var caseProperty) && caseProperty.ValueKind != JsonValueKind.Null)
            {
                if (!TryGetGuid(caseProperty, out var value))
                {
                    return Invalid("payload", "caseId must be a non-empty uuid");
                }

                caseId = value;
            }

            return new AuditEntry(
                eventId,
                eventType,
                eventVersion,
                typeMatch.Groups["context"].Value,
                AuditTime.Normalize(occurredAt),
                subject.Type,
                subject.Id,
                caseId,
                FindActor(payload),
                TraceIdOf(traceParent),
                canonical);
        }
    }

    /// <summary>Checks whether a text is a contract type name: <c>carebridge.&lt;context&gt;.&lt;event&gt;</c> in kebab case.</summary>
    /// <param name="eventType">The text.</param>
    /// <returns><see langword="true"/> when it is.</returns>
    public static bool IsEventType(string? eventType) =>
        eventType is { Length: <= MaxEventTypeLength } && EventTypePattern().IsMatch(eventType);

    /// <summary>
    /// The aggregate the event is about: the longest leading words of the event name that name an <c>…Id</c> property
    /// (<c>care-plan-activated</c>: <c>carePlanActivatedId</c>, then <c>carePlanId</c>), else the first <c>…Id</c>
    /// property that holds a uuid.
    /// </summary>
    private static (string Type, Guid Id)? FindSubject(JsonElement payload, string eventName)
    {
        var words = eventName.Split('-');
        for (var count = words.Length; count > 0; count--)
        {
            var name = CamelCase(words.AsSpan(0, count)) + "Id";
            if (payload.TryGetProperty(name, out var property) && TryGetGuid(property, out var id))
            {
                return (string.Join('-', words.AsSpan(0, count).ToArray()), id);
            }
        }

        foreach (var property in payload.EnumerateObject())
        {
            if (property.Name.Length > 2
                && property.Name.EndsWith("Id", StringComparison.Ordinal)
                && !property.Name.EndsWith(ActorSuffix, StringComparison.Ordinal)
                && TryGetGuid(property.Value, out var id))
            {
                return (KebabCase(property.Name[..^2]), id);
            }
        }

        return null;
    }

    private static Guid? FindActor(JsonElement payload)
    {
        foreach (var property in payload.EnumerateObject())
        {
            if (property.Name.EndsWith(ActorSuffix, StringComparison.Ordinal) && TryGetGuid(property.Value, out var id))
            {
                return id;
            }
        }

        return null;
    }

    private static bool TryGetGuid(JsonElement value, out Guid id)
    {
        id = Guid.Empty;
        return value.ValueKind == JsonValueKind.String && Guid.TryParse(value.GetString(), out id) && id != Guid.Empty;
    }

    private static string? TraceIdOf(string? traceParent)
    {
        if (traceParent is null)
        {
            return null;
        }

        var match = TraceParentPattern().Match(traceParent);
        return match.Success && match.Groups["trace"].Value.AsSpan().ContainsAnyExcept('0') ? match.Groups["trace"].Value : null;
    }

    private static string CamelCase(ReadOnlySpan<string> words)
    {
        var result = words[0];
        for (var index = 1; index < words.Length; index++)
        {
            result += char.ToUpperInvariant(words[index][0]) + words[index][1..];
        }

        return result;
    }

    private static string KebabCase(string camelCase)
    {
        var result = new System.Text.StringBuilder(camelCase.Length + 4);
        foreach (var character in camelCase)
        {
            if (char.IsAsciiLetterUpper(character))
            {
                result.Append('-').Append(char.ToLowerInvariant(character));
            }
            else
            {
                result.Append(character);
            }
        }

        var kebab = result.ToString().TrimStart('-');
        return kebab.Length > MaxSubjectTypeLength ? kebab[..MaxSubjectTypeLength] : kebab;
    }

    private static DomainError.ValidationFailed Invalid(string field, string problem) => new(field, problem);

    [GeneratedRegex(@"^carebridge\.(?<context>[a-z][a-z0-9]*(?:-[a-z0-9]+)*)\.(?<event>[a-z][a-z0-9]*(?:-[a-z0-9]+)*)$", RegexOptions.CultureInvariant)]
    private static partial Regex EventTypePattern();

    [GeneratedRegex("^00-(?<trace>[0-9a-f]{32})-[0-9a-f]{16}-[0-9a-f]{2}$", RegexOptions.CultureInvariant)]
    private static partial Regex TraceParentPattern();
}
