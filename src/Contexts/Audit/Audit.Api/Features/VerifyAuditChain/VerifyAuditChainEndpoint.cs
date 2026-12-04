using Audit.Api.Features.Shared;
using Audit.Api.Infrastructure.Persistence;
using Audit.Api.Infrastructure.Telemetry;
using Audit.Domain.Chain;
using CareBridge.BuildingBlocks.Api.Endpoints;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Audit.Api.Features.VerifyAuditChain;

/// <summary>Whether the chain verified.</summary>
internal enum ChainVerificationStatus
{
    /// <summary>Every record links to the one before it and hashes to its stored hash.</summary>
    Intact,

    /// <summary>A record does not: <see cref="VerifyAuditChainResponse.BrokenAt"/> says which and why.</summary>
    Broken,
}

/// <summary>The first broken link of the chain.</summary>
/// <param name="Sequence">The sequence number of the record that fails, or for a gap the one that is missing.</param>
/// <param name="Reason">Why: sequenceGap, previousHashMismatch, hashMismatch or unknownHashVersion.</param>
/// <param name="Explanation">A sentence that explains the reason. It never quotes a stored value.</param>
internal sealed record ChainBreakResponse(long Sequence, ChainBreak Reason, string Explanation);

/// <summary>The result of verifying the audit chain.</summary>
/// <param name="Status">intact or broken.</param>
/// <param name="RecordCount">How many records verified: all of them when intact, those before the broken link otherwise.</param>
/// <param name="LastSequence">The sequence number of the last record that verified; 0 if none did.</param>
/// <param name="LastHash">The hash of the last record that verified; 64 zeros if none did. Keep it as an external anchor: a later verification must reach it again.</param>
/// <param name="BrokenAt">The first broken link, or <see langword="null"/> when the chain is intact.</param>
/// <param name="VerifiedAt">When the verification finished, in UTC.</param>
internal sealed record VerifyAuditChainResponse(
    ChainVerificationStatus Status,
    long RecordCount,
    long LastSequence,
    string LastHash,
    ChainBreakResponse? BrokenAt,
    DateTimeOffset VerifiedAt)
{
    /// <summary>Maps a chain status.</summary>
    /// <param name="status">The status.</param>
    /// <param name="verifiedAt">When the verification finished.</param>
    /// <returns>The response.</returns>
    public static VerifyAuditChainResponse From(ChainStatus status, DateTimeOffset verifiedAt) => status switch
    {
        ChainIntact intact => new VerifyAuditChainResponse(
            ChainVerificationStatus.Intact, intact.RecordCount, intact.LastSequence, intact.LastHash, null, verifiedAt),
        ChainBroken broken => new VerifyAuditChainResponse(
            ChainVerificationStatus.Broken,
            broken.VerifiedCount,
            broken.LastIntactSequence,
            broken.LastIntactHash,
            new ChainBreakResponse(broken.Sequence, broken.Reason, broken.Explanation),
            verifiedAt),
    };
}

/// <summary>
/// Maps <c>GET /api/v1/audit-records:verify</c>, a read-only custom method on the collection (AIP-136): recomputes the
/// hash chain from the first record to the last and reports it intact or the first broken link. A broken chain is still a
/// <c>200</c>: the verification ran; its result is the finding.
/// </summary>
internal sealed class VerifyAuditChainEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapGet("/", Handle)
            .WithName("VerifyAuditChain")
            .WithSummary("Verify the audit chain")
            .WithDescription(
                "Recomputes the SHA-256 hash chain of the audit log in sequence order. Intact: every record links to the "
                + "record before it and hashes to its stored hash; the response gives the record count and the last hash. "
                + "Broken: the response names the first record that fails and why (a missing sequence number, a link to "
                + "another hash, or fields that no longer match the record's hash). Removing records from the end of the "
                + "log leaves no broken link; compare lastSequence and lastHash with an earlier verification to detect it.")
            .AddOpenApiOperationTransformer(AuditApiExamples.VerifyAuditChain);

    private static async Task<Ok<VerifyAuditChainResponse>> Handle(
        AuditDbContext db,
        AuditMetrics metrics,
        TimeProvider clock,
        ILogger<VerifyAuditChainEndpoint> logger,
        CancellationToken cancellationToken)
    {
        using var activity = AuditTelemetry.ActivitySource.StartActivity("VerifyAuditChain");

        // Streamed in sequence order, one record at a time: memory stays flat however long the log is. A single query
        // reads one snapshot, so appends that commit meanwhile are simply not part of this verification.
        var verifier = new ChainVerifier();
        await foreach (var record in db.AuditRecords.AsNoTracking().OrderBy(record => record.Sequence).AsAsyncEnumerable()
            .WithCancellation(cancellationToken))
        {
            if (!verifier.Accept(record))
            {
                break;
            }
        }

        var status = verifier.Status;
        var response = VerifyAuditChainResponse.From(status, clock.GetUtcNow());
        activity?.SetTag(AuditTelemetry.VerifiedCountAttribute, response.RecordCount);
        if (status is ChainBroken broken)
        {
            metrics.ChainVerified(ChainOutcome.Broken);
            VerifyAuditChainLog.Broken(logger, broken.Sequence, broken.Reason, broken.VerifiedCount);
        }
        else
        {
            metrics.ChainVerified(ChainOutcome.Intact);
        }

        return TypedResults.Ok(response);
    }
}

/// <summary>The verification's log messages.</summary>
internal static partial class VerifyAuditChainLog
{
    [LoggerMessage(Level = LogLevel.Warning, Message = "The audit chain is broken at record {Sequence} ({Reason}); {VerifiedCount} records verified before it.")]
    public static partial void Broken(ILogger logger, long sequence, ChainBreak reason, long verifiedCount);
}
