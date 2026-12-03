namespace Monitoring.Domain.Common;

/// <summary>
/// Why the domain refused a command. The domain never throws for invalid input or a broken business rule; it
/// returns one of these instead. The hierarchy is closed: the private constructor allows only the nested records, so
/// a <c>switch</c> over them is complete. The API layer maps each kind to one HTTP status: a validation failure to
/// <c>400</c>, an invalid transition or a broken rule of the alert lifecycle (#72) to <c>409</c>.
/// </summary>
public abstract record DomainError
{
    private DomainError()
    {
    }

    /// <summary>
    /// An input value is malformed or implausible: an unknown observation code, a unit that is not the code's unit, a
    /// value outside the plausible range, an effective time in the future. Maps to 400.
    /// </summary>
    /// <param name="Field">The name of the input, in camelCase, for example <c>unit</c>.</param>
    /// <param name="Problem">What is wrong with it. Never contains the rejected value.</param>
    public sealed record ValidationFailed(string Field, string Problem) : DomainError;

    /// <summary>
    /// The action is not allowed in the current state, for example acknowledging an alert that is already acknowledged or
    /// resolving a resolved one. Maps to 409.
    /// </summary>
    /// <param name="Entity">The kind of thing, for example <c>Alert</c>.</param>
    /// <param name="EntityId">Its identity.</param>
    /// <param name="From">Its current status.</param>
    /// <param name="Action">The refused action, for example <c>Acknowledge</c>.</param>
    public sealed record InvalidTransition(string Entity, Guid EntityId, string From, string Action) : DomainError;

    /// <summary>
    /// The state allows the action, but a business rule does not, for example escalating an alert that is not Critical.
    /// Maps to 409.
    /// </summary>
    /// <param name="Rule">A stable rule code, for example <c>alert.escalation-needs-critical</c>.</param>
    /// <param name="Problem">A sentence that explains the rule.</param>
    public sealed record RuleViolated(string Rule, string Problem) : DomainError;
}
