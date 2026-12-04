using System.Diagnostics;
using System.Diagnostics.Metrics;
using CareBridge.BuildingBlocks.Observability.Metrics;
using CareManagement.Domain.CarePlans;
using CareManagement.Domain.Cases;
using CareManagement.Domain.Common;

namespace CareManagement.Api.Infrastructure.Telemetry;

/// <summary>
/// The context's telemetry names. The <see cref="ActivitySource"/> and the meter are both named
/// <c>CareBridge.CareManagement</c>, so ServiceDefaults exports them through its <c>CareBridge.*</c> wildcards without any
/// registration (docs/developer/observability.md).
/// </summary>
internal static class CareManagementTelemetry
{
    /// <summary>The name of the context's <see cref="ActivitySource"/> and meter.</summary>
    public const string Name = "CareBridge.CareManagement";

    /// <summary>The span attribute that carries the case's id. Ids are allowed in spans, never in metric tags.</summary>
    public const string CaseIdAttribute = "carebridge.case.id";

    /// <summary>The span attribute that carries the id of the milestone a command changes.</summary>
    public const string MilestoneIdAttribute = "carebridge.milestone.id";

    /// <summary>The span attribute that carries the number of care plans a scheduler run changed.</summary>
    public const string CarePlansChangedAttribute = "carebridge.care_plans.changed";

    /// <summary>The span attribute that carries the number of care plans a scheduler run skipped because they changed concurrently.</summary>
    public const string CarePlansSkippedAttribute = "carebridge.care_plans.skipped";

    /// <summary>The span attribute that carries the template of the case's care plan, for example <c>general@1</c>.</summary>
    public const string CarePlanTemplateAttribute = "carebridge.care_plan.template";

    /// <summary>Gets the context's spans: one per use case that is worth its own span in a trace.</summary>
    public static ActivitySource ActivitySource { get; } = new(Name);
}

/// <summary>
/// The context's domain metrics on the <c>CareBridge.CareManagement</c> meter. Instruments follow the metric conventions
/// (<c>carebridge.&lt;things&gt;.&lt;what happened&gt;</c>, UCUM units, bounded tag values), which
/// <see cref="CareBridgeMeterExtensions"/> checks when the meter is created. Public only because the Wolverine message
/// handlers, whose generated code lives in another assembly, take it as a parameter.
/// </summary>
public sealed class CareManagementMetrics
{
    /// <summary>The counter of cases opened at intake.</summary>
    public const string CasesOpened = "carebridge.cases.opened";

    /// <summary>The counter of case status changes after intake, tagged with the status the case moved to.</summary>
    public const string CasesTransitioned = "carebridge.cases.transitioned";

    /// <summary>
    /// The counter of milestone status changes, tagged with the status the milestone moved to: Due and Missed come from
    /// the milestone scheduler, Completed and Skipped from coordinators.
    /// </summary>
    public const string MilestonesTransitioned = "carebridge.milestones.transitioned";

    /// <summary>The counter of care plans that completed because their last milestone was resolved.</summary>
    public const string CarePlansCompleted = "carebridge.care_plans.completed";

    /// <summary>
    /// The counter of task and appointment completions received from coordination, tagged with the source
    /// (<see cref="MilestoneSourceKind"/>) and what care-management did with them (<see cref="MilestoneCompletionOutcome"/>).
    /// </summary>
    public const string MilestoneCompletionsReceived = "carebridge.milestone_completions.received";

    private static readonly MetricTagKey CaseStatusTag = MetricTagKey.Create("carebridge.case.status");
    private static readonly MetricTagKey MilestoneStatusTag = MetricTagKey.Create("carebridge.milestone.status");
    private static readonly MetricTagKey CompletionSourceTag = MetricTagKey.Create("carebridge.completion.source");
    private static readonly MetricTagKey CompletionOutcomeTag = MetricTagKey.Create("carebridge.completion.outcome");

    private readonly Counter<long> _casesOpened;
    private readonly Counter<long> _casesTransitioned;
    private readonly Counter<long> _milestonesTransitioned;
    private readonly Counter<long> _carePlansCompleted;
    private readonly Counter<long> _milestoneCompletionsReceived;

    /// <summary>Initializes a new instance of the <see cref="CareManagementMetrics"/> class.</summary>
    /// <param name="meterFactory">The meter factory.</param>
    public CareManagementMetrics(IMeterFactory meterFactory)
    {
        var meter = meterFactory.CreateCareBridgeMeter(CareManagementTelemetry.Name);
        _casesOpened = meter.CreateCareBridgeCounter(CasesOpened, "{case}", "Cases opened at intake, each with an active care plan.");
        _casesTransitioned = meter.CreateCareBridgeCounter(CasesTransitioned, "{case}", "Case status changes after intake, by target status.");
        _milestonesTransitioned = meter.CreateCareBridgeCounter(
            MilestonesTransitioned,
            "{milestone}",
            "Milestone status changes, by target status: due and missed from the scheduler, completed and skipped from coordinators.");
        _carePlansCompleted = meter.CreateCareBridgeCounter(CarePlansCompleted, "{care_plan}", "Care plans completed because every milestone was resolved.");
        _milestoneCompletionsReceived = meter.CreateCareBridgeCounter(
            MilestoneCompletionsReceived,
            "{event}",
            "Task and appointment completions received from coordination, by source and by what care-management did with them.");
    }

    /// <summary>Records an opened case, after its transaction committed.</summary>
    public void CaseOpened() => _casesOpened.Add(1);

    /// <summary>Records a case status change, after its transaction committed.</summary>
    /// <param name="to">The status the case moved to.</param>
    public void CaseTransitioned(CaseStatus to) => _casesTransitioned.Add(1, CaseStatusTag.With(to));

    /// <summary>
    /// Records the changes to a care plan, after its transaction committed, from the domain events the plan raised: one
    /// milestone transition per milestone event, and the plan's completion.
    /// </summary>
    /// <param name="events">The plan's dequeued domain events.</param>
    public void CarePlanChanged(IEnumerable<IDomainEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);

        foreach (var domainEvent in events)
        {
            MilestoneStatus? to = domainEvent switch
            {
                MilestoneBecameDue => MilestoneStatus.Due,
                MilestoneMissed => MilestoneStatus.Missed,
                MilestoneCompleted => MilestoneStatus.Completed,
                MilestoneSkipped => MilestoneStatus.Skipped,
                _ => null,
            };
            if (to is { } status)
            {
                _milestonesTransitioned.Add(1, MilestoneStatusTag.With(status));
            }
            else if (domainEvent is CarePlanCompleted)
            {
                _carePlansCompleted.Add(1);
            }
        }
    }

    /// <summary>Records a task or appointment completion received from coordination, after its transaction committed.</summary>
    /// <param name="source">Task or appointment.</param>
    /// <param name="outcome">What care-management did with it.</param>
    public void MilestoneCompletionReceived(MilestoneSourceKind source, MilestoneCompletionOutcome outcome) =>
        _milestoneCompletionsReceived.Add(1, CompletionSourceTag.With(source), CompletionOutcomeTag.With(outcome));
}

/// <summary>What care-management did with a task or appointment completion from coordination.</summary>
public enum MilestoneCompletionOutcome
{
    /// <summary>The milestone was completed.</summary>
    Completed,

    /// <summary>The milestone had been missed and was completed late by its follow-up task or appointment (#79).</summary>
    CompletedLate,

    /// <summary>The milestone was already completed: nothing changed (a redelivery, or a second task for it).</summary>
    AlreadyCompleted,

    /// <summary>The task or appointment is not linked to a milestone: nothing to do.</summary>
    NotLinked,

    /// <summary>No care plan has the milestone: logged and dropped.</summary>
    UnknownMilestone,

    /// <summary>The milestone belongs to another case than the event names: logged and dropped.</summary>
    CaseMismatch,

    /// <summary>The plan was canceled (or is still a draft), or the milestone was skipped: logged and dropped.</summary>
    NotCompletable,
}
