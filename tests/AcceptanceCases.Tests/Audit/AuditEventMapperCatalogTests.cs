using System.Globalization;
using System.Text.Json;
using CareBridge.AuditService.Handlers;
using CareBridge.AuditService.Models;
using CareBridge.BuildingBlocks.Testing.AcceptanceCases;
using CareBridge.Shared.Contracts.Events;
using CareBridge.Shared.Contracts.Serialization;

namespace AcceptanceCases.Tests.Audit;

/// <summary>A case of <c>audit/audit-event-mapper</c>: legacy events and the fields every mapped record must have.</summary>
public sealed class AuditMapperCase : AcceptanceCase
{
    public AuditMapperGiven Given { get; set; } = new();

    public AuditMapperThen Then { get; set; } = new();
}

public sealed class AuditMapperGiven
{
    public IReadOnlyList<CatalogEvent> Events { get; set; } = [];
}

/// <summary>An integration event in a catalog: its type name and its JSON body.</summary>
public sealed class CatalogEvent
{
    public string Type { get; set; } = string.Empty;

    public JsonElement Data { get; set; }
}

public sealed class AuditMapperThen
{
    public string? EventType { get; set; }

    public string? Action { get; set; }

    public string? EntityType { get; set; }

    public string? ServiceSource { get; set; }

    public Guid? EntityId { get; set; }

    public Guid? CaseId { get; set; }

    public string? ActorId { get; set; }

    public string? ActorRole { get; set; }

    public string? CorrelationId { get; set; }

    public DateTimeOffset? Timestamp { get; set; }

    public IReadOnlyList<string> PayloadContains { get; set; } = [];

    public IReadOnlyList<string> EventTypeExcludes { get; set; } = [];

    public IReadOnlyList<string> NotEmpty { get; set; } = [];
}

/// <summary>
/// Runs every audit mapping case against the legacy <see cref="AuditEventMapper"/>, so the catalog that #84 re-keys
/// to the v2 events is proven to describe the legacy behavior. Deleted at #89.
/// </summary>
public sealed class AuditEventMapperCatalogTests
{
    public const string Catalog = "audit/audit-event-mapper";

    public static TheoryData<CatalogCase<AuditMapperCase>> Cases =>
        AcceptanceCaseCatalog.TheoryData<AuditMapperCase>(Catalog, includeSuperseded: true);

    [Theory]
    [MemberData(nameof(Cases))]
    public void Map_LegacyMapper_MatchesCatalog(CatalogCase<AuditMapperCase> testCase)
    {
        var (given, then) = (testCase.Case.Given, testCase.Case.Then);

        var records = given.Events.Select(e => (e.Type, Record: AuditEventMapper.Map(ToLegacyEvent(e)))).ToList();

        records.SelectMany(r => Actual(r.Record, then).Select(line => $"{r.Type}: {line}"))
            .ShouldBe(records.SelectMany(r => Expected(then).Select(line => $"{r.Type}: {line}")));
    }

    private static IntegrationEvent ToLegacyEvent(CatalogEvent catalogEvent)
    {
        var type = typeof(IntegrationEvent).Assembly.GetType($"{typeof(IntegrationEvent).Namespace}.{catalogEvent.Type}")
            ?? throw new InvalidOperationException($"Unknown legacy event type '{catalogEvent.Type}'.");
        return (IntegrationEvent)catalogEvent.Data.Deserialize(type, JsonDefaults.Options)!;
    }

    // Each expectation becomes a "field = value" line; the actual record is rendered with the same lines, so the
    // assertion compares two lists and a failure names the field and both values.
    private static IEnumerable<string> Expected(AuditMapperThen then) =>
        Lines(then, record: null);

    private static IEnumerable<string> Actual(AuditEvent record, AuditMapperThen then) =>
        Lines(then, record);

    private static IEnumerable<string> Lines(AuditMapperThen then, AuditEvent? record)
    {
        string Value<T>(T? expected, Func<AuditEvent, T> actual) =>
            Format(record is null ? expected : actual(record));

        return new[]
            {
                then.EventType is null ? null : $"eventType = {Value(then.EventType, r => r.EventType)}",
                then.Action is null ? null : $"action = {Value(then.Action, r => r.Action)}",
                then.EntityType is null ? null : $"entityType = {Value(then.EntityType, r => r.EntityType)}",
                then.ServiceSource is null ? null : $"serviceSource = {Value(then.ServiceSource, r => r.ServiceSource)}",
                then.EntityId is null ? null : $"entityId = {Value(then.EntityId, r => (Guid?)r.EntityId)}",
                then.CaseId is null ? null : $"caseId = {Value(then.CaseId, r => (Guid?)r.CaseId)}",
                then.ActorId is null ? null : $"actorId = {Value(then.ActorId, r => r.ActorId)}",
                then.ActorRole is null ? null : $"actorRole = {Value(then.ActorRole, r => r.ActorRole)}",
                then.CorrelationId is null ? null : $"correlationId = {Value(then.CorrelationId, r => r.CorrelationId)}",
                then.Timestamp is null ? null : $"timestamp = {Value(then.Timestamp, r => (DateTimeOffset?)r.Timestamp)}",
            }
            .Concat(then.PayloadContains.Select(text =>
                $"payload contains '{text}' = {record is null || record.Payload.Contains(text, StringComparison.Ordinal)}"))
            .Concat(then.EventTypeExcludes.Select(text =>
                $"eventType excludes '{text}' = {record is null || !record.EventType.Contains(text, StringComparison.Ordinal)}"))
            .Concat(then.NotEmpty.Select(field => $"{field} not empty = {record is null || IsNotEmpty(record, field)}"))
            .OfType<string>();
    }

    private static bool IsNotEmpty(AuditEvent record, string field) => field switch
    {
        "eventType" => record.EventType.Length > 0,
        "action" => record.Action.Length > 0,
        "entityType" => record.EntityType.Length > 0,
        "serviceSource" => record.ServiceSource.Length > 0,
        "entityId" => record.EntityId != Guid.Empty,
        "caseId" => record.CaseId != Guid.Empty,
        _ => throw new InvalidOperationException($"The catalog names an unknown field '{field}' in notEmpty."),
    };

    private static string Format<T>(T value) => value switch
    {
        null => "(null)",
        DateTimeOffset instant => instant.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty,
    };
}
