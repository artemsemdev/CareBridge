using System.ComponentModel;
using System.Globalization;
using System.Text;
using Audit.Api.Features.Shared;
using Audit.Api.Infrastructure.Persistence;
using Audit.Domain.Records;
using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Api.Validation;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Audit.Api.Features.ExportAuditRecords;

/// <summary>
/// Maps <c>GET /api/v1/audit-records:export?caseId=</c>, a read-only custom method on the collection (AIP-136): the
/// audit trail of one case as a CSV file (RFC 4180), in sequence order, streamed row by row.
/// </summary>
internal sealed class ExportAuditRecordsEndpoint : IEndpoint
{
    /// <summary>The media type of the export.</summary>
    public const string CsvMediaType = "text/csv";

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapGet("/", Handle)
            .WithName("ExportAuditRecords")
            .WithSummary("Export the audit trail of a case")
            .WithDescription(
                "Returns every audit record of one case as CSV (RFC 4180, UTF-8, a header row), in sequence order, with the "
                + "payload as JSON and each record's previous hash and hash. A case without records gives the header row only.")
            .Produces<string>(StatusCodes.Status200OK, CsvMediaType)
            .ProducesValidationProblem()
            .AddOpenApiOperationTransformer(AuditApiExamples.ExportAuditRecords);

    private static PushStreamHttpResult Handle(
        [Description("The case whose audit trail to export.")][NotEmptyGuid] Guid caseId,
        AuditDbContext db,
        CancellationToken cancellationToken)
    {
        var records = db.AuditRecords.Matching(CaseFilter(caseId))
            .AsNoTracking()
            .OrderBy(record => record.Sequence)
            .AsAsyncEnumerable();

        return TypedResults.Stream(
            async body =>
            {
                await using var writer = new StreamWriter(body, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), leaveOpen: true);
                await AuditCsv.WriteAsync(writer, records, cancellationToken);
            },
            CsvMediaType + "; charset=utf-8",
            FileName(caseId));
    }

    /// <summary>The file name of a case's export.</summary>
    /// <param name="caseId">The case.</param>
    /// <returns>The file name.</returns>
    public static string FileName(Guid caseId) => $"audit-trail-{caseId:D}.csv";

    private static AuditRecordFilter CaseFilter(Guid caseId) =>
        AuditRecordFilter.Create(caseId, null, null, null, null).Value as AuditRecordFilter
        ?? throw new InvalidOperationException("A non-empty case id always makes a valid filter.");
}

/// <summary>Writes audit records as CSV: RFC 4180 quoting, and no cell that a spreadsheet would run as a formula.</summary>
internal static class AuditCsv
{
    /// <summary>The header row's columns, in order.</summary>
    public static readonly IReadOnlyList<string> Columns =
    [
        "sequence", "recordId", "eventId", "eventType", "eventVersion", "source", "occurredAt", "recordedAt",
        "subjectType", "subjectId", "caseId", "actorId", "traceId", "payload", "hashVersion", "previousHash", "hash",
    ];

    /// <summary>Writes the header row and one row per record.</summary>
    /// <param name="writer">The writer.</param>
    /// <param name="records">The records, in order.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when every row is written and flushed.</returns>
    public static async Task WriteAsync(TextWriter writer, IAsyncEnumerable<AuditRecord> records, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(records);

        await writer.WriteAsync(Row(Columns).AsMemory(), cancellationToken);
        await foreach (var record in records.WithCancellation(cancellationToken))
        {
            await writer.WriteAsync(Row(Cells(record)).AsMemory(), cancellationToken);
        }

        await writer.FlushAsync(cancellationToken);
    }

    /// <summary>The cells of a record, in the order of <see cref="Columns"/>.</summary>
    /// <param name="record">The record.</param>
    /// <returns>The cells.</returns>
    public static IReadOnlyList<string> Cells(AuditRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        return
        [
            record.Sequence.ToString(CultureInfo.InvariantCulture),
            record.Id.ToString("D"),
            record.EventId.ToString("D"),
            record.EventType,
            record.EventVersion.ToString(CultureInfo.InvariantCulture),
            record.Source,
            AuditTime.Format(record.OccurredAt),
            AuditTime.Format(record.RecordedAt),
            record.SubjectType,
            record.SubjectId.ToString("D"),
            record.CaseId?.ToString("D") ?? string.Empty,
            record.ActorUserId?.ToString("D") ?? string.Empty,
            record.TraceId ?? string.Empty,
            record.Payload,
            record.HashVersion.ToString(CultureInfo.InvariantCulture),
            record.PreviousHash,
            record.Hash,
        ];
    }

    /// <summary>Writes one row: the cells escaped, separated by commas, ended by CRLF.</summary>
    /// <param name="cells">The cells.</param>
    /// <returns>The row.</returns>
    public static string Row(IEnumerable<string> cells) => string.Join(',', cells.Select(Escape)) + "\r\n";

    /// <summary>
    /// Escapes a cell. A cell that starts with <c>=</c>, <c>+</c>, <c>-</c>, <c>@</c>, a tab or a carriage return is
    /// prefixed with an apostrophe, so a spreadsheet shows it as text instead of running it (OWASP CSV injection). A cell
    /// with a comma, a quote or a line break is quoted, its quotes doubled (RFC 4180).
    /// </summary>
    /// <param name="cell">The cell.</param>
    /// <returns>The escaped cell.</returns>
    public static string Escape(string cell)
    {
        ArgumentNullException.ThrowIfNull(cell);

        if (cell.Length > 0 && cell[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
        {
            cell = "'" + cell;
        }

        return cell.AsSpan().IndexOfAny(",\"\r\n") >= 0
            ? "\"" + cell.Replace("\"", "\"\"", StringComparison.Ordinal) + "\""
            : cell;
    }
}
