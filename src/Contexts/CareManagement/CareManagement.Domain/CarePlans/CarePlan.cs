using CareManagement.Domain.Common;

namespace CareManagement.Domain.CarePlans;

/// <summary>
/// The follow-up plan of a case: the milestones of one template version, with due dates, and where each stands.
/// A separate aggregate from <see cref="Cases.Case"/>, which it references by <see cref="CaseId"/>.
/// </summary>
/// <remarks>
/// <para>
/// State machine (context README): Draft → Active (<see cref="Activate"/>, needs at least one milestone),
/// Draft/Active → Canceled (<see cref="Cancel"/>, with a reason), Active → Completed automatically, exactly when the
/// last milestone reaches a terminal status. Completed and Canceled are terminal.
/// </para>
/// <para>
/// Milestones change only through the plan and only while it is Active, so a plan is Completed if and only if it was
/// activated and all its milestones are terminal. The one exception is a late completion (#79): a coordination task or
/// appointment completes a Missed milestone of an Active or Completed plan. It moves a resolved milestone to another
/// resolved status, so the plan's status does not change.
/// </para>
/// </remarks>
public sealed class CarePlan : AggregateRoot
{
    /// <summary>The largest number of milestones a plan may have.</summary>
    public const int MaxMilestones = 50;

    private const string EntityName = nameof(CarePlan);

    private readonly List<Milestone> _milestones = [];

    private CarePlan(Guid id, Guid caseId, TemplateRef template, DateTimeOffset now)
        : base(id)
    {
        CaseId = caseId;
        Template = template;
        Status = CarePlanStatus.Draft;
        CreatedAt = now;
    }

#pragma warning disable CS8618 // The object-relational mapper sets every property when it materializes a care plan (#63).
    private CarePlan()
    {
    }
#pragma warning restore CS8618

    /// <summary>Gets the case the plan belongs to.</summary>
    public Guid CaseId { get; }

    /// <summary>Gets the template version the plan was created from.</summary>
    public TemplateRef Template { get; }

    /// <summary>Gets the current status.</summary>
    public CarePlanStatus Status { get; private set; }

    /// <summary>Gets when the plan was created.</summary>
    public DateTimeOffset CreatedAt { get; }

    /// <summary>Gets when the plan was activated; <see langword="null"/> while it is a draft or if it was canceled as one.</summary>
    public DateTimeOffset? ActivatedAt { get; private set; }

    /// <summary>Gets when the plan reached a terminal status, Completed or Canceled.</summary>
    public DateTimeOffset? EndedAt { get; private set; }

    /// <summary>Gets why the plan was canceled; <see langword="null"/> unless <see cref="Status"/> is Canceled.</summary>
    public Reason? CancellationReason { get; private set; }

    /// <summary>Gets the milestones, in the order of the template. Read-only: change them through the plan.</summary>
    public IReadOnlyList<Milestone> Milestones => _milestones.AsReadOnly();

    /// <summary>Gets a value indicating whether the plan is Completed or Canceled and can no longer change.</summary>
    public bool IsTerminal => Status is CarePlanStatus.Completed or CarePlanStatus.Canceled;

    /// <summary>Creates a draft plan for a case from a template, and raises <see cref="CarePlanDrafted"/>.</summary>
    /// <param name="caseId">The case the plan is for.</param>
    /// <param name="template">The template version the milestones come from.</param>
    /// <param name="milestones">The template's milestones, with due dates; at most <see cref="MaxMilestones"/>.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The draft plan, or <see cref="DomainError.ValidationFailed"/>.</returns>
    public static Result<CarePlan> CreateDraft(
        Guid caseId,
        TemplateRef template,
        IReadOnlyCollection<MilestoneDefinition> milestones,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(milestones);

        if (caseId == Guid.Empty)
        {
            return new DomainError.ValidationFailed("caseId", "The case id must not be empty.");
        }

        if (milestones.Count > MaxMilestones)
        {
            return new DomainError.ValidationFailed("milestones", $"A care plan has at most {MaxMilestones} milestones.");
        }

        var plan = new CarePlan(Guid.CreateVersion7(now), caseId, template, now);
        foreach (var definition in milestones)
        {
            ArgumentNullException.ThrowIfNull(definition, nameof(milestones));
            plan._milestones.Add(new Milestone(Guid.CreateVersion7(now), definition));
        }

        plan.Raise(new CarePlanDrafted(plan.Id, caseId, template.Code, template.Version, now));
        return plan;
    }

    /// <summary>
    /// Starts tracking the milestones: Draft → Active. Run it through
    /// <see cref="Policies.CaseLifecyclePolicy.ActivateCarePlan"/> so the case is activated with it.
    /// </summary>
    /// <param name="now">The current time.</param>
    /// <returns>
    /// The transition, <see cref="DomainError.InvalidTransition"/> unless the plan is a draft, or
    /// <see cref="DomainError.RuleViolated"/> (<c>care-plan.has-no-milestones</c>) when it has no milestones.
    /// </returns>
    public Result<Transition<CarePlanStatus>> Activate(DateTimeOffset now)
    {
        if (CheckActivate() is { } error)
        {
            return error;
        }

        var transition = MoveTo(CarePlanStatus.Active);
        ActivatedAt = now;
        Raise(new CarePlanActivated(Id, CaseId, now));
        return transition;
    }

    /// <summary>Stops the plan: Draft or Active → Canceled. Milestones keep the status they had.</summary>
    /// <param name="reason">Why the plan is canceled. Stored on the plan, not in the event.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The transition, or <see cref="DomainError.InvalidTransition"/> for a completed or canceled plan.</returns>
    public Result<Transition<CarePlanStatus>> Cancel(Reason reason, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(reason);

        if (IsTerminal)
        {
            return InvalidTransition(nameof(Cancel));
        }

        var transition = MoveTo(CarePlanStatus.Canceled);
        CancellationReason = reason;
        EndedAt = now;
        Raise(new CarePlanCanceled(Id, CaseId, transition.From, now));
        return transition;
    }

    /// <summary>Marks a pending milestone due once its due date is reached: Pending → Due.</summary>
    /// <param name="milestoneId">The milestone.</param>
    /// <param name="now">The current time; its calendar date must be on or after the due date.</param>
    /// <returns>
    /// The milestone's transition, <see cref="DomainError.NotFound"/>, <see cref="DomainError.InvalidTransition"/>
    /// (plan not active or milestone not pending) or <see cref="DomainError.RuleViolated"/>
    /// (<c>milestone.not-yet-due</c>).
    /// </returns>
    public Result<Transition<MilestoneStatus>> MarkMilestoneDue(Guid milestoneId, DateTimeOffset now)
    {
        var lookup = FindForChange(milestoneId, nameof(MarkMilestoneDue));
        if (lookup.Value is not Milestone milestone)
        {
            return lookup.Error!;
        }

        var result = milestone.MarkDue(now);
        if (result.IsSuccess)
        {
            Raise(new MilestoneBecameDue(Id, CaseId, milestone.Id, milestone.Code, milestone.DueDate, now));
        }

        return result;
    }

    /// <summary>
    /// Completes a milestone: Pending or Due → Completed. When it was the last open milestone, the plan moves to
    /// Completed. Idempotent: completing an already completed milestone returns <see cref="AlreadyCompleted"/> and
    /// changes nothing, whatever the plan's status, so a redelivered completion event is harmless.
    /// </summary>
    /// <remarks>
    /// <b>Late completion (#79).</b> A task or appointment (not <see cref="MilestoneSource.Manual"/>) also completes a
    /// <b>Missed</b> milestone: Missed → Completed, with <see cref="MilestoneCompleted.From"/> Missed. Coordination
    /// creates a follow-up task for every missed milestone, and completing that task is the evidence that the follow-up
    /// happened after all. It applies while the plan is Active, and also once the plan is Completed, which it is when the
    /// missed milestone was its last open one: every milestone stays resolved, so the plan stays Completed and raises no
    /// second <see cref="CarePlanCompleted"/>. A canceled plan's milestones are not changed. A coordinator cannot complete a
    /// missed milestone directly; a skipped milestone is never completed.
    /// </remarks>
    /// <param name="milestoneId">The milestone.</param>
    /// <param name="source">What completed it: <see cref="MilestoneSource.Manual"/>, a task or an appointment.</param>
    /// <param name="now">The current time.</param>
    /// <returns>
    /// <see cref="CompletionRecorded"/>, <see cref="AlreadyCompleted"/>, or <see cref="DomainError.NotFound"/> or
    /// <see cref="DomainError.InvalidTransition"/> (plan not active, the milestone was skipped, or it was missed and the
    /// completion is manual).
    /// </returns>
    public CompleteMilestoneResult CompleteMilestone(Guid milestoneId, MilestoneSource source, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(source);

        if (Find(milestoneId) is { Status: MilestoneStatus.Completed } done)
        {
            return new AlreadyCompleted(done.Id, done.CompletedBy!, done.ResolvedAt!.Value);
        }

        var lookup = FindForCompletion(milestoneId, source);
        if (lookup.Value is not Milestone milestone)
        {
            return lookup.Error!;
        }

        var result = milestone.Complete(source, now);
        if (result.Value is not Transition<MilestoneStatus> transition)
        {
            return result.Error!;
        }

        Raise(new MilestoneCompleted(Id, CaseId, milestone.Id, milestone.Code, transition.From, source, now));
        CompleteIfAllMilestonesResolved(now);
        return new CompletionRecorded(milestone.Id, transition);
    }

    /// <summary>
    /// Skips a milestone that does not apply: Pending or Due → Skipped. When it was the last open milestone, the plan
    /// moves to Completed.
    /// </summary>
    /// <param name="milestoneId">The milestone.</param>
    /// <param name="reason">Why it is skipped. Stored on the milestone, not in the event.</param>
    /// <param name="now">The current time.</param>
    /// <returns>
    /// The milestone's transition, <see cref="DomainError.NotFound"/> or <see cref="DomainError.InvalidTransition"/>.
    /// </returns>
    public Result<Transition<MilestoneStatus>> SkipMilestone(Guid milestoneId, Reason reason, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(reason);

        var lookup = FindForChange(milestoneId, nameof(SkipMilestone));
        if (lookup.Value is not Milestone milestone)
        {
            return lookup.Error!;
        }

        var result = milestone.Skip(reason, now);
        if (result.Value is Transition<MilestoneStatus> transition)
        {
            Raise(new MilestoneSkipped(Id, CaseId, milestone.Id, milestone.Code, transition.From, now));
            CompleteIfAllMilestonesResolved(now);
        }

        return result;
    }

    /// <summary>
    /// Records that a due milestone was not done in time: Due → Missed. When it was the last open milestone, the plan
    /// moves to Completed. The scheduler decides when a due milestone counts as missed (#64).
    /// </summary>
    /// <param name="milestoneId">The milestone.</param>
    /// <param name="now">The current time.</param>
    /// <returns>
    /// The milestone's transition, <see cref="DomainError.NotFound"/> or <see cref="DomainError.InvalidTransition"/>.
    /// </returns>
    public Result<Transition<MilestoneStatus>> MarkMilestoneMissed(Guid milestoneId, DateTimeOffset now)
    {
        var lookup = FindForChange(milestoneId, nameof(MarkMilestoneMissed));
        if (lookup.Value is not Milestone milestone)
        {
            return lookup.Error!;
        }

        var result = milestone.MarkMissed(now);
        if (result.IsSuccess)
        {
            Raise(new MilestoneMissed(Id, CaseId, milestone.Id, milestone.Code, milestone.DueDate, now));
            CompleteIfAllMilestonesResolved(now);
        }

        return result;
    }

    /// <summary>Checks <see cref="Activate"/> without changing anything.</summary>
    /// <returns><see langword="null"/> when the plan can be activated; otherwise the error it would return.</returns>
    internal DomainError? CheckActivate()
    {
        if (Status != CarePlanStatus.Draft)
        {
            return InvalidTransition(nameof(Activate));
        }

        return _milestones.Count == 0
            ? new DomainError.RuleViolated("care-plan.has-no-milestones", "A care plan needs at least one milestone to be activated.")
            : null;
    }

    private Milestone? Find(Guid milestoneId) => _milestones.Find(milestone => milestone.Id == milestoneId);

    /// <summary>
    /// Finds a milestone that <see cref="CompleteMilestone"/> may change: as <see cref="FindForChange"/>, and also a missed
    /// milestone of a Completed plan for a late completion.
    /// </summary>
    private Result<Milestone> FindForCompletion(Guid milestoneId, MilestoneSource source) =>
        Status == CarePlanStatus.Completed && Find(milestoneId) is { } milestone && milestone.IsLateCompletionBy(source)
            ? milestone
            : FindForChange(milestoneId, nameof(CompleteMilestone));

    /// <summary>Finds a milestone that a command may change: it must exist, and the plan must be active.</summary>
    private Result<Milestone> FindForChange(Guid milestoneId, string action)
    {
        if (Find(milestoneId) is not { } milestone)
        {
            return new DomainError.NotFound(Milestone.EntityName, milestoneId);
        }

        return Status == CarePlanStatus.Active ? milestone : InvalidTransition(action);
    }

    private void CompleteIfAllMilestonesResolved(DateTimeOffset now)
    {
        if (Status != CarePlanStatus.Active || !_milestones.TrueForAll(milestone => milestone.IsTerminal))
        {
            return;
        }

        MoveTo(CarePlanStatus.Completed);
        EndedAt = now;
        Raise(new CarePlanCompleted(Id, CaseId, now));
    }

    private Transition<CarePlanStatus> MoveTo(CarePlanStatus target)
    {
        var from = Status;
        Status = target;
        return new Transition<CarePlanStatus>(from, target);
    }

    private DomainError.InvalidTransition InvalidTransition(string action) =>
        new(EntityName, Id, Status.ToString(), action);
}
