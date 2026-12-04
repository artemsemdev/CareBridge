namespace Notifications.Domain.Common;

/// <summary>
/// Why the domain refused a command. The domain never throws for invalid input or a broken business rule; it returns one
/// of these instead. The hierarchy is closed: the private constructor allows only the nested records, so a <c>switch</c>
/// over them is complete. The API layer maps a validation failure to <c>400</c> and an invalid transition to <c>409</c>;
/// the message handlers treat both as a broken contract of the event they handle.
/// </summary>
public abstract record DomainError
{
    private DomainError()
    {
    }

    /// <summary>
    /// An input value is malformed: an empty identifier, a rendered subject that is too long, a routing rule without a
    /// channel. Maps to 400.
    /// </summary>
    /// <param name="Field">The name of the input, in camelCase, for example <c>subject</c>.</param>
    /// <param name="Problem">What is wrong with it. Never contains the rejected value.</param>
    public sealed record ValidationFailed(string Field, string Problem) : DomainError;

    /// <summary>
    /// The action is not allowed in the current state, for example marking an e-mail as read or sending an e-mail that
    /// was sent already. Maps to 409.
    /// </summary>
    /// <param name="Entity">The kind of thing, for example <c>Notification</c>.</param>
    /// <param name="EntityId">Its identity.</param>
    /// <param name="From">Its current state.</param>
    /// <param name="Action">The refused action, for example <c>MarkRead</c>.</param>
    public sealed record InvalidTransition(string Entity, Guid EntityId, string From, string Action) : DomainError;
}
