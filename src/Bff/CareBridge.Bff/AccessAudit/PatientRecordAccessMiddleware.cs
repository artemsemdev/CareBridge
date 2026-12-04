using System.Diagnostics;
using CareBridge.BuildingBlocks.Security;
using Microsoft.AspNetCore.Http;

namespace CareBridge.Bff.AccessAudit;

/// <summary>
/// Audits the case-scoped reads that pass through the BFF's proxy (#85): after a <c>GET</c> of an audited route
/// (<see cref="AuditedReads"/>) is answered <c>2xx</c>, it publishes the audit context's <c>PatientRecordAccessed</c> for
/// the reader and each case read, once per user and case per window (<see cref="AccessWindow"/>). It runs in the YARP
/// pipeline, so it sees exactly the requests that reach a context API, with the session's user.
/// </summary>
/// <remarks>
/// <para>
/// The event carries ids, the route's template and a purpose code; never the URL as sent, a name, a role or anything
/// from the response (docs/architecture/event-contract-policy.md, section 4). Nothing here logs a case or a user.
/// </para>
/// <para>
/// The read is never held up or failed by the audit: the event is queued after the response has been proxied, and a
/// full queue drops it (counted and logged by <see cref="IAccessEventPublisher"/>).
/// </para>
/// </remarks>
/// <param name="next">The rest of the proxy pipeline.</param>
/// <param name="window">The aggregation window.</param>
/// <param name="publisher">The publisher.</param>
/// <param name="metrics">The metrics.</param>
/// <param name="clock">The clock: the access time and the event id.</param>
internal sealed class PatientRecordAccessMiddleware(
    RequestDelegate next,
    AccessWindow window,
    IAccessEventPublisher publisher,
    AccessAuditMetrics metrics,
    TimeProvider clock)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (!AuditedReads.TryMatch(context.Request, out var read))
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        // The read's trace, captured before YARP starts its forwarding span: the audit record links to the request.
        var traceParent = Activity.Current is { IdFormat: ActivityIdFormat.W3C } activity ? activity.Id : null;

        await next(context).ConfigureAwait(false);

        // A denied (401, 403), missing (404) or failed read disclosed nothing.
        if (context.Response.StatusCode is < StatusCodes.Status200OK or >= StatusCodes.Status300MultipleChoices
            || context.User.FindFirst(BffClaimTypes.Subject)?.Value is not { Length: > 0 } subject)
        {
            return;
        }

        var userId = SubjectUserIds.FromSubject(subject);
        var purpose = AccessPurposes.For(context.User);
        var accessedAt = clock.GetUtcNow();
        foreach (var caseId in read.CaseIds)
        {
            if (!window.TryOpen(userId, caseId))
            {
                metrics.Aggregated();
                continue;
            }

            publisher.TryPublish(new AccessEvent(
                Guid.CreateVersion7(accessedAt),
                new PatientRecordAccessedBody(caseId, userId, read.Route.RouteKey, purpose, accessedAt),
                traceParent));
        }
    }
}
