namespace CareManagement.Domain.Common;

/// <summary>
/// Why the domain refused a command. The domain never throws for invalid input or a broken business rule; it
/// returns one of these instead. The hierarchy is closed: the private constructor allows only the nested records, so
/// a <c>switch</c> over them is complete. The API layer (#63, #64) maps each kind to one HTTP status.
/// </summary>
public abstract record DomainError
{
    private DomainError()
    {
    }

    /// <summary>
    /// An input value is malformed: a patient reference, a diagnosis code, a date or a reason that breaks its format
    /// or range. Maps to 400.
    /// </summary>
    /// <param name="Field">The name of the input, in camelCase, for example <c>diagnosisCode</c>.</param>
    /// <param name="Problem">What is wrong with it. Never contains the rejected value.</param>
    public sealed record ValidationFailed(string Field, string Problem) : DomainError;

    /// <summary>
    /// The action is not allowed in the current state of the case, care plan or milestone, for example resuming a
    /// case that is not on hold. Maps to 409.
    /// </summary>
    /// <param name="Entity">The kind of thing: <c>Case</c>, <c>CarePlan</c> or <c>Milestone</c>.</param>
    /// <param name="EntityId">Its identity.</param>
    /// <param name="From">Its current status.</param>
    /// <param name="Action">The refused action, for example <c>Resume</c>.</param>
    public sealed record InvalidTransition(string Entity, Guid EntityId, string From, string Action) : DomainError;

    /// <summary>
    /// The state allows the action, but a business rule does not, for example activating a care plan without
    /// milestones or marking a milestone due before its due date. Maps to 409.
    /// </summary>
    /// <param name="Rule">A stable rule code, for example <c>care-plan.has-no-milestones</c>.</param>
    /// <param name="Problem">A sentence that explains the rule.</param>
    public sealed record RuleViolated(string Rule, string Problem) : DomainError;

    /// <summary>A part of the aggregate the command names does not exist, for example a milestone id. Maps to 404.</summary>
    /// <param name="Entity">The kind of thing, for example <c>Milestone</c>.</param>
    /// <param name="EntityId">The identity that was not found.</param>
    public sealed record NotFound(string Entity, Guid EntityId) : DomainError;
}
