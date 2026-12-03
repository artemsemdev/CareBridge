using System.Diagnostics;
using CareBridge.BuildingBlocks.Contracts;
using CareBridge.BuildingBlocks.Messaging;
using CareManagement.Domain.CarePlans;
using CareManagement.Domain.Cases;
using CareManagement.Domain.Common;
using Published = CareManagement.Contracts;

namespace CareManagement.Api.Features.Shared;

/// <summary>
/// Maps the aggregates' domain events to the context's integration events (CareManagement.Contracts, #65). Domain events
/// are in-process facts; integration events are the contract other contexts consume, PHI-minimized
/// (docs/architecture/event-contract-policy.md, section 4). The application layer dequeues an aggregate's domain events
/// before the commit, maps them here and stages the result with <see cref="IIntegrationEventPublisher"/>, so the events
/// and the aggregates are saved in one transaction.
/// </summary>
/// <remarks>
/// <list type="table">
///   <listheader><term>Domain event</term><description>Integration event</description></listheader>
///   <item><term><see cref="CaseOpened"/></term><description><see cref="Published.CaseOpened"/>, without the patient reference.</description></item>
///   <item><term><see cref="CaseStatusChanged"/></term><description><see cref="Published.CaseStatusChanged"/>, without the closure outcome.</description></item>
///   <item><term><see cref="CarePlanActivated"/></term><description><see cref="Published.CarePlanActivated"/>, with the template and every milestone, read from the plan.</description></item>
///   <item><term><see cref="MilestoneCompleted"/></term><description><see cref="Published.MilestoneCompleted"/>, with the source and its task or appointment id.</description></item>
///   <item><term><see cref="MilestoneSkipped"/></term><description><see cref="Published.MilestoneSkipped"/>, without the reason.</description></item>
///   <item><term><see cref="MilestoneMissed"/></term><description><see cref="Published.MilestoneMissed"/>.</description></item>
/// </list>
/// <para>
/// Not published: <see cref="CarePlanDrafted"/> (intake activates the plan in the same transaction),
/// <see cref="MilestoneBecameDue"/> (consumers have the due dates from <see cref="Published.CarePlanActivated"/>),
/// <see cref="CarePlanCompleted"/> (it follows from the milestone events) and <see cref="CarePlanCanceled"/> (only closing
/// or readmitting a case cancels a plan, and <see cref="Published.CaseStatusChanged"/> says so). Each can be added later
/// as a new event type, which is an additive change.
/// </para>
/// </remarks>
internal static class IntegrationEventMapper
{
    /// <summary>Maps domain events, in order, to the integration events they publish.</summary>
    /// <param name="domainEvents">The dequeued domain events of a case and, or, its care plan.</param>
    /// <param name="plan">
    /// The care plan the events are about, when they include <see cref="CarePlanActivated"/>: its template and milestones
    /// go into the integration event.
    /// </param>
    /// <returns>The integration events, in the order of the domain events.</returns>
    public static IReadOnlyList<IIntegrationEvent> Map(IEnumerable<IDomainEvent> domainEvents, CarePlan? plan = null)
    {
        ArgumentNullException.ThrowIfNull(domainEvents);

        var published = new List<IIntegrationEvent>();
        foreach (var domainEvent in domainEvents)
        {
            IIntegrationEvent? integrationEvent = domainEvent switch
            {
                CaseOpened opened => new Published.CaseOpened(opened.CaseId, opened.DischargedOn, opened.OccurredAt),
                CaseStatusChanged changed => new Published.CaseStatusChanged(changed.CaseId, Map(changed.To), Map(changed.From), changed.OccurredAt),
                CarePlanActivated activated => Map(activated, plan),
                MilestoneCompleted completed => Map(completed),
                MilestoneSkipped skipped => new Published.MilestoneSkipped(
                    skipped.MilestoneId, skipped.CarePlanId, skipped.CaseId, skipped.MilestoneCode, skipped.OccurredAt),
                MilestoneMissed missed => new Published.MilestoneMissed(
                    missed.MilestoneId, missed.CarePlanId, missed.CaseId, missed.MilestoneCode, missed.DueOn, missed.OccurredAt),
                CarePlanDrafted or MilestoneBecameDue or CarePlanCompleted or CarePlanCanceled => null,
                _ => throw new UnreachableException($"The domain event {domainEvent.GetType().Name} has no integration event mapping."),
            };

            if (integrationEvent is not null)
            {
                published.Add(integrationEvent);
            }
        }

        return published;
    }

    /// <summary>Stages integration events in the outbox of the current unit of work, in order.</summary>
    /// <param name="publisher">The publisher.</param>
    /// <param name="integrationEvents">The events.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when every event is staged.</returns>
    public static async Task PublishAllAsync(
        this IIntegrationEventPublisher publisher,
        IEnumerable<IIntegrationEvent> integrationEvents,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(publisher);
        ArgumentNullException.ThrowIfNull(integrationEvents);

        // Wolverine routes by the runtime type, so each event goes to its own topic.
        foreach (var integrationEvent in integrationEvents)
        {
            await publisher.PublishAsync(integrationEvent, cancellationToken);
        }
    }

    /// <summary>Maps a domain case status to its contract copy.</summary>
    /// <param name="status">The domain status.</param>
    /// <returns>The contract status.</returns>
    public static Published.CaseStatus Map(CaseStatus status) => status switch
    {
        CaseStatus.Open => Published.CaseStatus.Open,
        CaseStatus.Active => Published.CaseStatus.Active,
        CaseStatus.OnHold => Published.CaseStatus.OnHold,
        CaseStatus.Closed => Published.CaseStatus.Closed,
        CaseStatus.Readmitted => Published.CaseStatus.Readmitted,
        _ => throw new UnreachableException($"The case status {status} has no contract value."),
    };

    /// <summary>Maps a domain milestone kind to its contract copy.</summary>
    /// <param name="kind">The domain kind.</param>
    /// <returns>The contract kind.</returns>
    public static Published.MilestoneKind Map(MilestoneKind kind) => kind switch
    {
        MilestoneKind.PhoneCall => Published.MilestoneKind.PhoneCall,
        MilestoneKind.Appointment => Published.MilestoneKind.Appointment,
        MilestoneKind.MedicationReview => Published.MilestoneKind.MedicationReview,
        MilestoneKind.Education => Published.MilestoneKind.Education,
        MilestoneKind.SelfMonitoring => Published.MilestoneKind.SelfMonitoring,
        MilestoneKind.Other => Published.MilestoneKind.Other,
        _ => throw new UnreachableException($"The milestone kind {kind} has no contract value."),
    };

    /// <summary>Maps a domain milestone source kind to its contract copy.</summary>
    /// <param name="kind">The domain source kind.</param>
    /// <returns>The contract source.</returns>
    public static Published.MilestoneCompletionSource Map(MilestoneSourceKind kind) => kind switch
    {
        MilestoneSourceKind.Manual => Published.MilestoneCompletionSource.Manual,
        MilestoneSourceKind.Task => Published.MilestoneCompletionSource.Task,
        MilestoneSourceKind.Appointment => Published.MilestoneCompletionSource.Appointment,
        _ => throw new UnreachableException($"The milestone source {kind} has no contract value."),
    };

    private static Published.CarePlanActivated Map(CarePlanActivated activated, CarePlan? plan)
    {
        if (plan is null || plan.Id != activated.CarePlanId)
        {
            throw new InvalidOperationException(
                $"Mapping the activation of care plan {activated.CarePlanId} needs that plan, for its template and milestones.");
        }

        return new Published.CarePlanActivated(
            activated.CarePlanId,
            activated.CaseId,
            plan.Template.Code,
            plan.Template.Version,
            [.. plan.Milestones.Select(milestone => new Published.PlannedMilestone(milestone.Id, milestone.Code, Map(milestone.Kind), milestone.DueDate))],
            activated.OccurredAt);
    }

    private static Published.MilestoneCompleted Map(MilestoneCompleted completed) => new(
        completed.MilestoneId,
        completed.CarePlanId,
        completed.CaseId,
        completed.MilestoneCode,
        Map(completed.Source.Kind),
        completed.OccurredAt,
        TaskId: completed.Source.Kind == MilestoneSourceKind.Task ? completed.Source.ReferenceId : null,
        AppointmentId: completed.Source.Kind == MilestoneSourceKind.Appointment ? completed.Source.ReferenceId : null);
}
