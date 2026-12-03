using CareManagement.Domain.CarePlans;
using CareManagement.Domain.Cases;
using CareManagement.Domain.Common;

namespace CareManagement.Domain.Policies;

/// <summary>
/// The rules that span a <see cref="Case"/> and its <see cref="CarePlan"/>. Each method checks both aggregates first
/// and changes them only when every check passes, so a refused command leaves both unchanged. The application layer
/// loads both aggregates, calls one of these methods and saves both in one transaction (#63).
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Activating a care plan activates its case: the plan goes Draft → Active and the case Open → Active.</item>
/// <item>Closing a case cancels its care plan if the plan is still a draft or active.</item>
/// <item>Marking a case readmitted cancels its care plan if the plan is still a draft or active.</item>
/// </list>
/// Putting a case on hold or resuming it does not change the plan: milestones keep falling due, and coordinators
/// decide whether to skip them.
/// </remarks>
public static class CaseLifecyclePolicy
{
    /// <summary>The cancellation reason recorded on a plan whose case was closed.</summary>
    public const string CaseClosedReason = "The case was closed.";

    /// <summary>The cancellation reason recorded on a plan whose case was marked readmitted.</summary>
    public const string CaseReadmittedReason = "The patient was readmitted.";

    /// <summary>Activates a draft care plan and its open case together.</summary>
    /// <param name="case">The case, in Open.</param>
    /// <param name="plan">The case's care plan, in Draft with at least one milestone.</param>
    /// <param name="now">The current time.</param>
    /// <returns>
    /// The plan's transition, or the first error: <see cref="DomainError.RuleViolated"/>
    /// (<c>care-plan.belongs-to-another-case</c> or <c>care-plan.has-no-milestones</c>) or
    /// <see cref="DomainError.InvalidTransition"/> from the plan or the case.
    /// </returns>
    public static Result<Transition<CarePlanStatus>> ActivateCarePlan(Case @case, CarePlan plan, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(@case);
        ArgumentNullException.ThrowIfNull(plan);

        if ((CheckOwnership(@case, plan) ?? plan.CheckActivate() ?? @case.Check(CaseAction.Activate)) is { } error)
        {
            return error;
        }

        var transition = plan.Activate(now);
        _ = @case.Activate(now);
        return transition;
    }

    /// <summary>Closes a case with an outcome and cancels its care plan if the plan is a draft or active.</summary>
    /// <param name="case">The case, in Open, Active or OnHold.</param>
    /// <param name="plan">The case's care plan, or <see langword="null"/> when it has none.</param>
    /// <param name="outcome">Why the case is closed.</param>
    /// <param name="now">The current time.</param>
    /// <returns>
    /// The case's transition, or the first error: <see cref="DomainError.ValidationFailed"/> for an undefined outcome,
    /// <see cref="DomainError.RuleViolated"/> (<c>care-plan.belongs-to-another-case</c>) or
    /// <see cref="DomainError.InvalidTransition"/> from the case.
    /// </returns>
    public static Result<Transition<CaseStatus>> CloseCase(Case @case, CarePlan? plan, CaseOutcome outcome, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(@case);

        if (!Enum.IsDefined(outcome))
        {
            return new DomainError.ValidationFailed("outcome", "The outcome is not a known case outcome.");
        }

        return EndCase(@case, plan, CaseAction.Close, CaseClosedReason, () => @case.Close(outcome, now), now);
    }

    /// <summary>Marks a case readmitted and cancels its care plan if the plan is a draft or active.</summary>
    /// <param name="case">The case, in Active or OnHold.</param>
    /// <param name="plan">The case's care plan, or <see langword="null"/> when it has none.</param>
    /// <param name="now">The current time.</param>
    /// <returns>
    /// The case's transition, or the first error: <see cref="DomainError.RuleViolated"/>
    /// (<c>care-plan.belongs-to-another-case</c>) or <see cref="DomainError.InvalidTransition"/> from the case.
    /// </returns>
    public static Result<Transition<CaseStatus>> MarkCaseReadmitted(Case @case, CarePlan? plan, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(@case);

        return EndCase(@case, plan, CaseAction.MarkReadmitted, CaseReadmittedReason, () => @case.MarkReadmitted(now), now);
    }

    private static Result<Transition<CaseStatus>> EndCase(
        Case @case,
        CarePlan? plan,
        CaseAction action,
        string cancellationReason,
        Func<Result<Transition<CaseStatus>>> endCase,
        DateTimeOffset now)
    {
        DomainError? ownership = plan is null ? null : CheckOwnership(@case, plan);
        if ((ownership ?? @case.Check(action)) is { } error)
        {
            return error;
        }

        var transition = endCase();
        if (plan is { IsTerminal: false })
        {
            _ = plan.Cancel(Reason.FromSystem(cancellationReason), now);
        }

        return transition;
    }

    private static DomainError.RuleViolated? CheckOwnership(Case @case, CarePlan plan) =>
        plan.CaseId == @case.Id
            ? null
            : new DomainError.RuleViolated("care-plan.belongs-to-another-case", "The care plan belongs to another case.");
}
