using CareManagement.Api.Features.Shared;
using CareManagement.Api.Infrastructure.Persistence;
using CareManagement.Api.Infrastructure.Telemetry;
using CareManagement.Domain.CarePlans;
using CareManagement.Domain.Common;
using Microsoft.EntityFrameworkCore;
using Wolverine;

namespace CareManagement.Api.Features.CompleteMilestoneFromCoordination;

/// <summary>
/// Completes the milestone a coordination task or appointment carried (<see cref="TaskCompletedHandler"/>,
/// <see cref="AppointmentCompletedHandler"/>) through the domain's <see cref="CarePlan.CompleteMilestone"/>, with the
/// task or appointment as the <see cref="MilestoneSource"/>.
/// </summary>
/// <remarks>
/// <para>
/// Runs inside the handler's Wolverine transaction (the handlers take the <see cref="CareManagementDbContext"/>, so the
/// transactional middleware applies): the plan, the <c>milestone-completed</c> event the handler cascades into the
/// outbox and the inbox row that marks the message handled are committed together.
/// </para>
/// <para>
/// <b>Duplicates.</b> The durable inbox discards a redelivery of the same message id. A copy with a new id (a producer
/// that published twice, a second task for the same milestone) reaches the domain, which answers
/// <see cref="AlreadyCompleted"/>: nothing is saved and nothing is published.
/// </para>
/// <para>
/// <b>Concurrency.</b> The plan is saved under its optimistic concurrency token. A coordinator or the scheduler that
/// changed the plan in between makes the save throw <see cref="DbUpdateConcurrencyException"/>, which the messaging error
/// policy retries with back-off on a fresh DbContext (<c>Messaging:RetryDelays</c>); the retry sees the new state.
/// </para>
/// <para>
/// <b>Late completion (#79).</b> A milestone the scheduler marked Missed is completed late: monitoring raised an alert
/// for it, coordination created a follow-up task carrying its id, and that task's completion arrives here. The domain
/// moves it from Missed to Completed (also on a plan that completed when the milestone was missed) and the handler
/// publishes <c>milestone-completed</c> as for any completion. The whole chain is events: no context calls another.
/// </para>
/// <para>
/// <b>Nothing to complete.</b> An event without a milestone is not for care-management. A milestone no plan has, a
/// milestone of another case, a canceled plan or a skipped milestone is logged and dropped: the event is a fact from
/// another context that no retry and no replay can make applicable, so dead-lettering it would only raise an alert nobody
/// can act on. The counter <c>carebridge.milestone_completions.received</c> records every outcome.
/// </para>
/// </remarks>
internal static partial class CoordinationMilestoneCompletion
{
    /// <summary>Completes the milestone, or explains why not.</summary>
    /// <param name="completion">What coordination reported.</param>
    /// <param name="db">The context, in the handler's transaction.</param>
    /// <param name="metrics">The context's metrics.</param>
    /// <param name="logger">The handler's logger.</param>
    /// <param name="now">The current time.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The integration events to cascade into the outbox: <c>milestone-completed</c>, or none.</returns>
    public static async Task<OutgoingMessages> CompleteAsync(
        CoordinationCompletion completion,
        CareManagementDbContext db,
        CareManagementMetrics metrics,
        ILogger logger,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(completion);
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(metrics);
        ArgumentNullException.ThrowIfNull(logger);

        using var activity = CareManagementTelemetry.ActivitySource.StartActivity("CompleteMilestoneFromCoordination");
        activity?.SetTag(CareManagementTelemetry.CaseIdAttribute, completion.CaseId);

        var outgoing = new OutgoingMessages();
        if (completion.MilestoneId is not { } milestoneId)
        {
            metrics.MilestoneCompletionReceived(completion.SourceKind, MilestoneCompletionOutcome.NotLinked);
            return outgoing;
        }

        activity?.SetTag(CareManagementTelemetry.MilestoneIdAttribute, milestoneId);

        var plan = await db.CarePlansWithMilestones()
            .SingleOrDefaultAsync(candidate => candidate.Milestones.Any(milestone => milestone.Id == milestoneId), cancellationToken);
        if (plan is null)
        {
            LogUnknownMilestone(logger, completion.SourceKind, completion.ReferenceId, milestoneId);
            metrics.MilestoneCompletionReceived(completion.SourceKind, MilestoneCompletionOutcome.UnknownMilestone);
            return outgoing;
        }

        if (plan.CaseId != completion.CaseId)
        {
            LogCaseMismatch(logger, completion.SourceKind, completion.ReferenceId, milestoneId, completion.CaseId, plan.CaseId);
            metrics.MilestoneCompletionReceived(completion.SourceKind, MilestoneCompletionOutcome.CaseMismatch);
            return outgoing;
        }

        var source = completion.SourceKind == MilestoneSourceKind.Task
            ? MilestoneSource.FromTask(completion.ReferenceId)
            : MilestoneSource.FromAppointment(completion.ReferenceId);
        if (source.Value is not MilestoneSource milestoneSource)
        {
            // An empty task or appointment id breaks the producer's contract: a non-transient failure, dead-lettered.
            throw new CareBridge.BuildingBlocks.Messaging.NonTransientMessageException(
                $"The {completion.SourceKind} completion for milestone {milestoneId} has an empty id.");
        }

        switch (plan.CompleteMilestone(milestoneId, milestoneSource, now))
        {
            case CompletionRecorded recorded:
                var domainEvents = plan.DequeueDomainEvents();
                foreach (var integrationEvent in IntegrationEventMapper.Map(domainEvents, plan))
                {
                    outgoing.Add(integrationEvent);
                }

                // Saved here rather than by the transactional middleware alone, so a concurrent change fails before the
                // metrics count it; the middleware commits the transaction with the outbox and inbox rows.
                await db.SaveChangesAsync(cancellationToken);
                var late = recorded.Transition.From == MilestoneStatus.Missed;
                LogCompleted(logger, completion.SourceKind, completion.ReferenceId, milestoneId, plan.CaseId, recorded.Transition.From);
                metrics.CarePlanChanged(domainEvents);
                metrics.MilestoneCompletionReceived(
                    completion.SourceKind,
                    late ? MilestoneCompletionOutcome.CompletedLate : MilestoneCompletionOutcome.Completed);
                return outgoing;

            case AlreadyCompleted already:
                LogAlreadyCompleted(logger, completion.SourceKind, completion.ReferenceId, milestoneId, already.CompletedBy.Kind);
                metrics.MilestoneCompletionReceived(completion.SourceKind, MilestoneCompletionOutcome.AlreadyCompleted);
                return outgoing;

            case DomainError error:
                LogNotCompletable(logger, completion.SourceKind, completion.ReferenceId, milestoneId, plan.Status, error.GetType().Name);
                metrics.MilestoneCompletionReceived(completion.SourceKind, MilestoneCompletionOutcome.NotCompletable);
                return outgoing;
        }

        throw new System.Diagnostics.UnreachableException("CompleteMilestoneResult has three cases.");
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Source} {ReferenceId} completed milestone {MilestoneId} of case {CaseId} (it was {From}).")]
    private static partial void LogCompleted(ILogger logger, MilestoneSourceKind source, Guid referenceId, Guid milestoneId, Guid caseId, MilestoneStatus from);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Source} {ReferenceId} names milestone {MilestoneId}, which no care plan has; the event is dropped.")]
    private static partial void LogUnknownMilestone(ILogger logger, MilestoneSourceKind source, Guid referenceId, Guid milestoneId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Source} {ReferenceId} names milestone {MilestoneId} of case {EventCaseId}, but the milestone belongs to case {PlanCaseId}; the event is dropped.")]
    private static partial void LogCaseMismatch(ILogger logger, MilestoneSourceKind source, Guid referenceId, Guid milestoneId, Guid eventCaseId, Guid planCaseId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "{Source} {ReferenceId}: milestone {MilestoneId} was already completed ({CompletedBy}); nothing changed.")]
    private static partial void LogAlreadyCompleted(ILogger logger, MilestoneSourceKind source, Guid referenceId, Guid milestoneId, MilestoneSourceKind completedBy);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Source} {ReferenceId}: milestone {MilestoneId} cannot be completed (care plan {PlanStatus}, {Refusal}); the event is dropped.")]
    private static partial void LogNotCompletable(ILogger logger, MilestoneSourceKind source, Guid referenceId, Guid milestoneId, CarePlanStatus planStatus, string refusal);
}

/// <summary>A task or appointment completion from coordination, as care-management needs it.</summary>
/// <param name="SourceKind">Task or appointment.</param>
/// <param name="ReferenceId">The task or appointment id.</param>
/// <param name="CaseId">The case the event names.</param>
/// <param name="MilestoneId">The milestone it satisfies, if any.</param>
internal sealed record CoordinationCompletion(MilestoneSourceKind SourceKind, Guid ReferenceId, Guid CaseId, Guid? MilestoneId);
