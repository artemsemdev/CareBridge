using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Audit.Api.Features.ListAuditRecords;
using Audit.Api.Features.RecordEvents;
using Audit.Api.Features.Shared;
using Audit.Api.Infrastructure.Persistence;
using Audit.Api.Tests.Infrastructure;
using Audit.Domain.Chain;
using Audit.Domain.Common;
using Audit.Domain.Records;
using CareBridge.BuildingBlocks.Api.Pagination;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Audit.Integration.Tests.AcceptanceCases;

/// <summary>
/// The append-only store as the legacy store catalog (<c>audit/in-memory-audit-store</c>) sees it: a database of its
/// own, appended to by the audit consumer's <see cref="AuditAppender"/> (one transaction per record, as the handler
/// does) and queried by the list endpoint's handler, both as the runtime login. Symbolic values of the catalog become
/// GUIDs: equal names, equal GUIDs.
/// </summary>
/// <remarks>
/// A catalog record becomes an audited v2 event: <c>eventType</c> CaseCreated or <c>entityType</c> Case is a
/// <c>case-opened</c>, AlertRaised or Alert an <c>alert-raised</c>; a record with an actor (other than <c>system</c>,
/// which is no actor in v2) a <c>task-completed</c> by that user; anything else a <c>task-created</c>. Its
/// <c>entityId</c> is the subject, its <c>timestamp</c> when the event occurred.
/// </remarks>
internal sealed class AcceptanceStore
{
    /// <summary>When a record without a timestamp occurred.</summary>
    public static readonly DateTimeOffset DefaultOccurredAt = new(2026, 1, 15, 9, 30, 0, TimeSpan.Zero);

    private readonly Dictionary<string, Guid> _symbols = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Guid> _recordIdsByRef = new(StringComparer.Ordinal);
    private readonly Dictionary<Guid, string> _refsByRecordId = [];
    private readonly AuditAppender _appender;
    private readonly CursorPaginator _paginator;
    private readonly string _connectionString;

    private AcceptanceStore(AuditDatabase database, AuditAppender appender, CursorPaginator paginator)
    {
        Database = database;
        _appender = appender;
        _paginator = paginator;

        // Up to 100 concurrent appends and queries share at most 20 connections: the server allows 100 in all.
        _connectionString = new NpgsqlConnectionStringBuilder(database.RuntimeConnectionString) { MaxPoolSize = 20 }.ConnectionString;
    }

    /// <summary>Gets the database.</summary>
    public AuditDatabase Database { get; }

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    /// <summary>Creates a store on a database of its own.</summary>
    /// <param name="database">The migrated database.</param>
    /// <param name="clock">The API's clock.</param>
    /// <param name="paginator">The API's paginator.</param>
    /// <returns>The store.</returns>
    public static AcceptanceStore Create(AuditDatabase database, TimeProvider clock, CursorPaginator paginator) =>
        new(database, new AuditAppender(clock), paginator);

    /// <summary>The GUID a symbolic value stands for.</summary>
    /// <param name="name">The symbolic value.</param>
    /// <returns>The GUID.</returns>
    public Guid Symbol(string name)
    {
        if (!_symbols.TryGetValue(name, out var id))
        {
            id = Guid.CreateVersion7();
            _symbols[name] = id;
        }

        return id;
    }

    /// <summary>Appends a catalog record in a transaction of its own; a record whose event is in the log already appends nothing.</summary>
    /// <param name="record">The catalog record.</param>
    /// <returns>A task that completes when the transaction has committed.</returns>
    public async Task AppendAsync(JsonElement record)
    {
        var entry = EntryOf(record);
        await using var db = OpenContext();
        await using var transaction = await db.Database.BeginTransactionAsync(CancellationToken);
        var outcome = await _appender.AppendAsync(db, entry, CancellationToken);
        await db.SaveChangesAsync(CancellationToken);
        await transaction.CommitAsync(CancellationToken);

        if (String(record, "ref") is { } name)
        {
            // A record that appended nothing gets an id no record has.
            var id = outcome.Record?.Id ?? Guid.CreateVersion7();
            lock (_recordIdsByRef)
            {
                _recordIdsByRef[name] = id;
                _refsByRecordId[id] = name;
            }
        }
    }

    /// <summary>The ref of the record with an id (a ref, or a symbol of an unknown id).</summary>
    /// <param name="id">A ref or a symbolic value.</param>
    /// <returns>The ref, or <see langword="null"/> when no record has the id.</returns>
    public async Task<string?> GetByIdAsync(string id)
    {
        var recordId = _recordIdsByRef.TryGetValue(id, out var known) ? known : Symbol(id);
        await using var db = OpenContext();
        var record = await db.AuditRecords.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == recordId, CancellationToken);
        return record is null ? null : _refsByRecordId[record.Id];
    }

    /// <summary>The ref of the record of an event.</summary>
    /// <param name="eventId">The symbolic event id.</param>
    /// <returns>The ref, or <see langword="null"/> when no record has the event id.</returns>
    public async Task<string?> GetByEventIdAsync(string eventId)
    {
        var id = Symbol(eventId);
        await using var db = OpenContext();
        var record = await db.AuditRecords.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.EventId == id, CancellationToken);
        return record is null ? null : _refsByRecordId[record.Id];
    }

    /// <summary>A page of the list endpoint's query.</summary>
    /// <param name="filter">The catalog filter (its <c>limit</c> is the page size).</param>
    /// <param name="cursor">The cursor of the previous page.</param>
    /// <returns>The page, and the refs of its items (a record appended outside a case's records has none).</returns>
    public async Task<(PagedResponse<AuditRecordSummary> Page, IReadOnlyList<string?> Refs)> QueryAsync(JsonElement filter, string? cursor = null)
    {
        int? pageSize = filter.TryGetProperty("limit", out var limit) ? limit.GetInt32() : null;
        await using var db = OpenContext();
        var page = await new ListAuditRecordsHandler(db, _paginator).HandleAsync(FilterOf(filter), cursor, pageSize, CancellationToken);
        return (page, [.. page.Items.Select(item => _refsByRecordId.GetValueOrDefault(item.Id))]);
    }

    /// <summary>The number of records a catalog filter matches (a v2 page carries no total).</summary>
    /// <param name="filter">The catalog filter.</param>
    /// <returns>The number of matching records.</returns>
    public async Task<int> CountAsync(JsonElement filter)
    {
        await using var db = OpenContext();
        return await db.AuditRecords.Matching(FilterOf(filter)).CountAsync(CancellationToken);
    }

    /// <summary>Verifies the whole chain.</summary>
    /// <returns>The chain's status.</returns>
    public async Task<ChainStatus> VerifyAsync()
    {
        await using var db = OpenContext();
        var records = await db.AuditRecords.AsNoTracking().OrderBy(record => record.Sequence).ToListAsync(CancellationToken);
        return ChainVerifier.Verify(records);
    }

    /// <summary>The sequence numbers of the chain, in order.</summary>
    /// <returns>The sequence numbers.</returns>
    public async Task<IReadOnlyList<long>> SequencesAsync()
    {
        await using var db = OpenContext();
        return await db.AuditRecords.OrderBy(record => record.Sequence).Select(record => record.Sequence).ToListAsync(CancellationToken);
    }

    private static string? String(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static DateTimeOffset? Instant(JsonElement element, string name) =>
        String(element, name) is { } text ? DateTimeOffset.Parse(text, CultureInfo.InvariantCulture) : null;

    private static string EventTypeOf(string legacyType) => legacyType switch
    {
        "CaseCreated" => "carebridge.care-management.case-opened",
        "AlertRaised" => "carebridge.monitoring.alert-raised",
        _ => throw new InvalidOperationException($"The catalog event type '{legacyType}' has no v2 counterpart in this runner."),
    };

    private static string SubjectTypeOf(string entityType) => entityType switch
    {
        "Case" => "case",
        "Alert" => "alert",
        _ => throw new InvalidOperationException($"The catalog entity type '{entityType}' has no v2 counterpart in this runner."),
    };

    private AuditDbContext OpenContext() => AuditDatabase.Open(_connectionString);

    private AuditRecordFilter FilterOf(JsonElement filter)
    {
        var actor = String(filter, "actorId");
        var result = AuditRecordFilter.Create(
            String(filter, "caseId") is { } caseId ? Symbol(caseId) : null,
            actor is null or "system" ? null : Symbol(actor),
            String(filter, "eventType") is { } eventType ? EventTypeOf(eventType) : null,
            Instant(filter, "from"),
            Instant(filter, "to"),
            String(filter, "entityType") is { } entityType ? SubjectTypeOf(entityType) : null,
            String(filter, "entityId") is { } entityId ? Symbol(entityId) : null);
        return result switch
        {
            AuditRecordFilter valid => valid,
            DomainError error => throw new InvalidOperationException($"The catalog filter is invalid: {error}."),
        };
    }

    private AuditEntry EntryOf(JsonElement record)
    {
        Guid SymbolOr(string field) => String(record, field) is { } name ? Symbol(name) : Guid.CreateVersion7();

        var eventId = SymbolOr("eventId");
        var caseId = SymbolOr("caseId");
        var subjectId = SymbolOr("entityId");
        var actor = String(record, "actorId") is { } actorName and not "system" ? Symbol(actorName) : (Guid?)null;
        var occurredAt = Instant(record, "timestamp") ?? DefaultOccurredAt;
        var at = occurredAt.ToString("O", CultureInfo.InvariantCulture);

        var kind = (String(record, "entityType"), String(record, "eventType")) switch
        {
            ("Alert", _) or (_, "AlertRaised") => "alert",
            ("Case", _) or (_, "CaseCreated") => "case",
            (null, null) => actor is null ? "task-created" : "task-completed",
            var other => throw new InvalidOperationException($"The catalog record {other} has no v2 counterpart in this runner."),
        };

        var (type, data) = kind switch
        {
            "alert" => ("carebridge.monitoring.alert-raised", new JsonObject
            {
                ["alertId"] = subjectId,
                ["caseId"] = caseId,
                ["alertType"] = "threshold",
                ["severity"] = "high",
                ["raisedAt"] = at,
                ["ruleCode"] = "threshold.blood-pressure-systolic",
                ["ruleVersion"] = 1,
                ["observationId"] = null,
                ["milestoneId"] = null,
            }),
            "case" => ("carebridge.care-management.case-opened", new JsonObject
            {
                ["caseId"] = String(record, "entityId") is null ? caseId : subjectId,
                ["dischargedOn"] = "2026-01-14",
                ["openedAt"] = at,
            }),
            "task-completed" => ("carebridge.coordination.task-completed", new JsonObject
            {
                ["taskId"] = subjectId,
                ["caseId"] = caseId,
                ["completedByUserId"] = actor,
                ["completedAt"] = at,
                ["alertId"] = null,
                ["milestoneId"] = null,
            }),
            _ => ("carebridge.coordination.task-created", new JsonObject
            {
                ["taskId"] = subjectId,
                ["caseId"] = caseId,
                ["taskTypeCode"] = "follow-up-call",
                ["priority"] = "high",
                ["dueAt"] = at,
                ["createdAt"] = at,
                ["alertId"] = null,
                ["milestoneId"] = null,
            }),
        };

        return AuditEntry.FromEvent(eventId, type, 1, occurredAt, null, data.ToJsonString()) switch
        {
            AuditEntry entry => entry,
            DomainError error => throw new InvalidOperationException($"The catalog record cannot be audited: {error}."),
        };
    }
}
