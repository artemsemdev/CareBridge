namespace Coordination.Domain.Common;

/// <summary>
/// Why the domain refused a command. The domain never throws for invalid input or a broken business rule; it returns one
/// of these instead. The hierarchy is closed: the private constructor allows only the nested records, so a <c>switch</c>
/// over them is complete. The API layer maps each kind to one HTTP status: a validation failure to <c>400</c>, an invalid
/// transition or a broken rule to <c>409</c>, and an action the caller's permission allows but the task does not
/// (resource-based narrowing, ADR-018 §3) to <c>403</c>.
/// </summary>
public abstract record DomainError
{
    private DomainError()
    {
    }

    /// <summary>An input value is malformed or out of range: an empty case id, a blank title, a due date in the past. Maps to 400.</summary>
    /// <param name="Field">The name of the input, in camelCase, for example <c>title</c>.</param>
    /// <param name="Problem">What is wrong with it. Never contains the rejected value.</param>
    public sealed record ValidationFailed(string Field, string Problem) : DomainError;

    /// <summary>
    /// The action is not allowed in the current state, for example completing a task that was never started or changing a
    /// completed one. Maps to 409.
    /// </summary>
    /// <param name="Entity">The kind of thing, for example <c>Task</c>.</param>
    /// <param name="EntityId">Its identity.</param>
    /// <param name="From">Its current status.</param>
    /// <param name="Action">The refused action, for example <c>Complete</c>.</param>
    public sealed record InvalidTransition(string Entity, Guid EntityId, string From, string Action) : DomainError;

    /// <summary>The state allows the action, but a business rule does not. Maps to 409.</summary>
    /// <param name="Rule">A stable rule code, for example <c>task.due-date-in-the-past</c>.</param>
    /// <param name="Problem">A sentence that explains the rule.</param>
    public sealed record RuleViolated(string Rule, string Problem) : DomainError;

    /// <summary>
    /// The caller's permission allows the action in general, but not on this task: resource-based narrowing (ADR-018 §3),
    /// for example completing a task assigned to someone else. It never widens access. Maps to 403.
    /// </summary>
    /// <param name="Rule">A stable rule code, for example <c>task.only-assignee-completes</c>.</param>
    /// <param name="Problem">A sentence that explains the rule.</param>
    public sealed record NotPermitted(string Rule, string Problem) : DomainError;
}
