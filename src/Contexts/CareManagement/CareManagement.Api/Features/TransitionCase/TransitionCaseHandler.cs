using CareBridge.BuildingBlocks.Api.Concurrency;
using CareBridge.BuildingBlocks.Messaging;
using CareManagement.Api.Features.Shared;
using CareManagement.Api.Infrastructure.Persistence;
using CareManagement.Api.Infrastructure.Telemetry;
using CareManagement.Domain.CarePlans;
using CareManagement.Domain.Cases;
using CareManagement.Domain.Common;
using CareManagement.Domain.Policies;
using Microsoft.EntityFrameworkCore;

namespace CareManagement.Api.Features.TransitionCase;

/// <summary>
/// Changes the status of a case under optimistic concurrency:
/// <list type="number">
///   <item>loads the case (<c>404</c> when it does not exist) and compares <c>If-Match</c> with its version
///   (<c>412</c> when stale);</item>
///   <item>runs the action: <c>putOnHold</c> and <c>resume</c> on the case alone; <c>close</c> and
///   <c>markReadmitted</c> through <see cref="CaseLifecyclePolicy"/>, which cancels the care plan with the case;</item>
///   <item>saves the case and the plan in one transaction. EF Core checks both rows' <c>xmin</c>, so a change that
///   slipped in between the load and the save is a <c>412</c> as well, and nothing is saved.</item>
/// </list>
/// The integration event <c>case-status-changed</c> is staged in the outbox of the same transaction (#65).
/// </summary>
internal sealed class TransitionCaseHandler(
    CareManagementDbContext db,
    IIntegrationEventPublisher events,
    IUnitOfWork unitOfWork,
    CareManagementMetrics metrics,
    TimeProvider timeProvider)
{
    public async Task<TransitionCaseResult> HandleAsync(
        Guid id,
        TransitionCaseRequest request,
        Func<string, IfMatchResult> checkIfMatch,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(checkIfMatch);

        using var activity = CareManagementTelemetry.ActivitySource.StartActivity("TransitionCase");
        activity?.SetTag(CareManagementTelemetry.CaseIdAttribute, id);

        var @case = await db.Cases.SingleOrDefaultAsync(@case => @case.Id == id, cancellationToken);
        if (@case is null)
        {
            return new TransitionCaseResult.CaseNotFound();
        }

        var current = EntityTags.FromVersion(db.VersionOf(@case));
        switch (checkIfMatch(current))
        {
            case IfMatchResult.Missing:
                return new TransitionCaseResult.PreconditionRequired();
            case IfMatchResult.Failed:
                return new TransitionCaseResult.Stale(current);
        }

        var plan = await db.FindCurrentCarePlanAsync(id, cancellationToken);
        var now = timeProvider.GetUtcNow();
        var result = Apply(@case, plan, request, now);
        if (result.Error is { } error)
        {
            return new TransitionCaseResult.Refused(error);
        }

        // case-status-changed joins the transaction through the outbox. The plan's cancellation (closing, readmission)
        // publishes nothing of its own: the case's new status says it.
        await events.PublishAllAsync(
            IntegrationEventMapper.Map([.. @case.DequeueDomainEvents(), .. plan?.DequeueDomainEvents() ?? []], plan),
            cancellationToken);

        try
        {
            await unitOfWork.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Someone changed the case or its plan after it was loaded; nothing was saved or published. Report the
            // version the client has to read.
            db.ChangeTracker.Clear();
            return new TransitionCaseResult.Stale(current);
        }

        metrics.CaseTransitioned(@case.Status);
        return new TransitionCaseResult.Transitioned(CaseRepresentation.From(@case, plan, db.VersionOf(@case)));
    }

    private static Result<Transition<CaseStatus>> Apply(Case @case, CarePlan? plan, TransitionCaseRequest request, DateTimeOffset now) =>
        request.Action switch
        {
            TransitionCaseRequest.PutOnHold => Reason.Create(request.Reason) switch
            {
                Reason reason => @case.PutOnHold(reason, now),
                DomainError error => error,
            },
            TransitionCaseRequest.Resume => @case.Resume(now),
            TransitionCaseRequest.Close when request.ParsedOutcome is { } outcome => CaseLifecyclePolicy.CloseCase(@case, plan, outcome, now),
            TransitionCaseRequest.MarkReadmitted => CaseLifecyclePolicy.MarkCaseReadmitted(@case, plan, now),
            _ => new DomainError.ValidationFailed("action", "The action or its fields are not valid."),
        };
}

/// <summary>What <see cref="TransitionCaseHandler"/> did. The endpoint maps each case to one response.</summary>
internal abstract record TransitionCaseResult
{
    private TransitionCaseResult()
    {
    }

    /// <summary>The case moved; its new representation and version.</summary>
    /// <param name="Case">The case after the transition.</param>
    public sealed record Transitioned(CaseRepresentation Case) : TransitionCaseResult;

    /// <summary>The case does not exist: <c>404</c>.</summary>
    public sealed record CaseNotFound : TransitionCaseResult;

    /// <summary>The request has no <c>If-Match</c>: <c>428</c>.</summary>
    public sealed record PreconditionRequired : TransitionCaseResult;

    /// <summary><c>If-Match</c> is not the case's current version: <c>412</c>.</summary>
    /// <param name="CurrentEntityTag">The version the case had when it was loaded.</param>
    public sealed record Stale(string CurrentEntityTag) : TransitionCaseResult;

    /// <summary>The domain refused the transition: <c>409</c> (or <c>400</c> for a validation failure).</summary>
    /// <param name="Error">Why.</param>
    public sealed record Refused(DomainError Error) : TransitionCaseResult;
}
