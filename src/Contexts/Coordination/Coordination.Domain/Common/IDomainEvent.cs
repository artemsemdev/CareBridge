namespace Coordination.Domain.Common;

/// <summary>
/// A fact that an aggregate records when its state changes. Domain events stay inside the context: the application
/// layer reads them after a command and decides which integration events to publish. They carry identifiers, codes and
/// instants only, never a title, a description or other free text.
/// </summary>
public interface IDomainEvent
{
    /// <summary>Gets the instant the change happened, as passed to the command.</summary>
    DateTimeOffset OccurredAt { get; }
}
