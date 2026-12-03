using CareBridge.BuildingBlocks.Api.Concurrency;
using CareBridge.BuildingBlocks.Api.Errors;
using CareBridge.BuildingBlocks.Data.Conventions;
using CareBridge.BuildingBlocks.Messaging;
using CareManagement.Api.Infrastructure.Persistence;
using CareManagement.Api.Infrastructure.Telemetry;
using CareManagement.Domain.CarePlans;
using CareManagement.Domain.Common;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace CareManagement.Api.Features.Shared;

/// <summary>
/// Runs a coordinator's milestone command (complete, skip) on a case's current care plan under optimistic concurrency:
/// <list type="number">
///   <item>loads the plan with its milestones (<c>404</c> when the case or its plan does not exist) and compares
///   <c>If-Match</c> with the plan's version (<c>412</c> when stale, unless the command has already been applied);</item>
///   <item>runs the command on the plan, which refuses an unknown milestone (<c>404</c>), an inactive plan or a
///   transition the milestone's status does not allow (<c>409</c>), and completes itself when the last milestone is
///   resolved;</item>
///   <item>saves the plan and its milestones in one transaction. The plan's row is updated with any milestone, so EF
///   Core's <c>WHERE xmin = ...</c> catches a concurrent change to any part of the plan, which is a <c>412</c> as well,
///   and nothing is saved. The integration events of the change (<c>milestone-completed</c>, <c>milestone-skipped</c>)
///   are staged in the outbox of the same transaction (#65).</item>
/// </list>
/// A command that changes nothing (completing a completed milestone) saves and publishes nothing and returns the plan as
/// it is.
/// </summary>
internal sealed class MilestoneCommandRunner(
    CareManagementDbContext db,
    IIntegrationEventPublisher events,
    IUnitOfWork unitOfWork,
    CareManagementMetrics metrics,
    TimeProvider timeProvider)
{
    /// <summary>Runs a command.</summary>
    /// <param name="command">The command: its name for the span, the case and milestone, and what it does to the plan.</param>
    /// <param name="checkIfMatch">Compares the request's <c>If-Match</c> with the plan's current entity tag.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>What happened.</returns>
    public async Task<MilestoneCommandResult> RunAsync(
        MilestoneCommand command,
        Func<string, IfMatchResult> checkIfMatch,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(checkIfMatch);

        using var activity = CareManagementTelemetry.ActivitySource.StartActivity(command.Name);
        activity?.SetTag(CareManagementTelemetry.CaseIdAttribute, command.CaseId);
        activity?.SetTag(CareManagementTelemetry.MilestoneIdAttribute, command.MilestoneId);

        var (caseExists, plan) = await db.FindCaseAndCurrentCarePlanAsync(command.CaseId, cancellationToken);
        if (plan is null)
        {
            return caseExists ? new MilestoneCommandResult.NoCarePlan() : new MilestoneCommandResult.CaseNotFound();
        }

        var current = EntityTags.FromVersion(db.VersionOf(plan));
        switch (checkIfMatch(current))
        {
            case IfMatchResult.Missing:
                return new MilestoneCommandResult.PreconditionRequired();
            case IfMatchResult.Failed:
                // RFC 9110, section 13.1.1: a state-changing request that has evidently been applied already may succeed
                // instead, so a client that retries a completion whose response it lost is not told it failed.
                return command.IsAlreadyApplied(plan)
                    ? new MilestoneCommandResult.Applied(CarePlanRepresentation.From(plan, db.VersionOf(plan)))
                    : new MilestoneCommandResult.Stale(current);
        }

        if (command.Apply(plan, timeProvider.GetUtcNow()) is { } error)
        {
            return new MilestoneCommandResult.Refused(error);
        }

        if (plan.DomainEvents.Count == 0)
        {
            // The domain raises an event for every change, so nothing changed: nothing to save or publish.
            return new MilestoneCommandResult.Applied(CarePlanRepresentation.From(plan, db.VersionOf(plan)));
        }

        // milestone-completed or milestone-skipped joins the transaction through the outbox.
        var domainEvents = plan.DequeueDomainEvents();
        await events.PublishAllAsync(IntegrationEventMapper.Map(domainEvents, plan), cancellationToken);

        try
        {
            await unitOfWork.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Someone changed the plan or one of its milestones after it was loaded. Report the version to read now.
            db.ChangeTracker.Clear();
            return new MilestoneCommandResult.Stale(EntityTags.FromVersion(await db.CarePlans
                .Where(candidate => candidate.Id == plan.Id)
                .Select(candidate => EF.Property<uint>(candidate, ConcurrencyToken.PropertyName))
                .SingleAsync(cancellationToken)));
        }

        metrics.CarePlanChanged(domainEvents);
        return new MilestoneCommandResult.Applied(CarePlanRepresentation.From(plan, db.VersionOf(plan)));
    }
}

/// <summary>A milestone command for <see cref="MilestoneCommandRunner"/>.</summary>
/// <param name="Name">The use case, for example <c>CompleteMilestone</c>: the name of its span.</param>
/// <param name="CaseId">The case whose current plan the command changes.</param>
/// <param name="MilestoneId">The milestone.</param>
/// <param name="Apply">Runs the command on the loaded plan; returns the domain's refusal, or <see langword="null"/>.</param>
/// <param name="IsAlreadyApplied">
/// Whether the plan already shows the command's effect, so a stale <c>If-Match</c> can still succeed. Only an idempotent
/// command (completion) says so.
/// </param>
internal sealed record MilestoneCommand(
    string Name,
    Guid CaseId,
    Guid MilestoneId,
    Func<CarePlan, DateTimeOffset, DomainError?> Apply,
    Func<CarePlan, bool> IsAlreadyApplied);

/// <summary>What <see cref="MilestoneCommandRunner"/> did. <see cref="ToHttpResult"/> maps each case to one response.</summary>
internal abstract record MilestoneCommandResult
{
    private MilestoneCommandResult()
    {
    }

    /// <summary>Maps a result to its response and sets the <c>ETag</c> header where the response has one.</summary>
    /// <param name="result">The result.</param>
    /// <param name="caseId">The case id, for the problem details.</param>
    /// <param name="response">The response, for the <c>ETag</c> header.</param>
    /// <returns>The response.</returns>
    public static Results<Ok<CarePlanResponse>, ProblemHttpResult> ToHttpResult(MilestoneCommandResult result, Guid caseId, HttpResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);

        switch (result)
        {
            case Applied applied:
                response.SetEntityTag(applied.Plan.EntityTag);
                return TypedResults.Ok(applied.Plan.Body);
            case CaseNotFound:
                return ApiProblems.NotFound($"Case {caseId} does not exist.");
            case NoCarePlan:
                return ApiProblems.NotFound($"Case {caseId} has no care plan.");
            case PreconditionRequired:
                return ApiProblems.PreconditionRequired("Changing a milestone needs an If-Match header with the care plan's ETag.");
            case Stale stale:
                response.SetEntityTag(stale.CurrentEntityTag);
                return ApiProblems.PreconditionFailed(
                    $"The care plan of case {caseId} changed since the If-Match version was read. Read it again and repeat the "
                    + "change if it still applies.");
            case Refused refused:
                return DomainProblems.ToProblem(refused.Error);
            default:
                throw new InvalidOperationException($"Unexpected milestone command result {result?.GetType().Name}.");
        }
    }

    /// <summary>The command was applied, or had been already; the plan and its version.</summary>
    /// <param name="Plan">The plan after the command.</param>
    public sealed record Applied(CarePlanRepresentation Plan) : MilestoneCommandResult;

    /// <summary>The case does not exist: <c>404</c>.</summary>
    public sealed record CaseNotFound : MilestoneCommandResult;

    /// <summary>The case has no care plan: <c>404</c>.</summary>
    public sealed record NoCarePlan : MilestoneCommandResult;

    /// <summary>The request has no <c>If-Match</c>: <c>428</c>.</summary>
    public sealed record PreconditionRequired : MilestoneCommandResult;

    /// <summary><c>If-Match</c> is not the plan's current version: <c>412</c>.</summary>
    /// <param name="CurrentEntityTag">The plan's current version.</param>
    public sealed record Stale(string CurrentEntityTag) : MilestoneCommandResult;

    /// <summary>The domain refused the command: <c>404</c>, <c>409</c> or <c>400</c> (<see cref="DomainProblems"/>).</summary>
    /// <param name="Error">Why.</param>
    public sealed record Refused(DomainError Error) : MilestoneCommandResult;
}
