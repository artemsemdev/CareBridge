namespace CareManagement.Domain.Common;

/// <summary>
/// The base of an aggregate root: an identity and the domain events recorded since they were last dequeued.
/// Only the aggregate itself records events; callers read or dequeue them.
/// </summary>
public abstract class AggregateRoot
{
    private readonly List<IDomainEvent> _domainEvents = [];

    /// <summary>Initializes a new aggregate with its identity.</summary>
    /// <param name="id">The identity. Never <see cref="Guid.Empty"/>.</param>
    protected AggregateRoot(Guid id)
    {
        Id = id;
    }

    /// <summary>Initializes an aggregate that an object-relational mapper materializes and fills in (#63).</summary>
    protected AggregateRoot()
    {
    }

    /// <summary>Gets the identity of the aggregate.</summary>
    public Guid Id { get; }

    /// <summary>Gets the domain events recorded since the last <see cref="DequeueDomainEvents"/>, oldest first.</summary>
    public IReadOnlyList<IDomainEvent> DomainEvents => _domainEvents.AsReadOnly();

    /// <summary>Returns the recorded domain events, oldest first, and forgets them.</summary>
    /// <returns>The events recorded since the previous call.</returns>
    public IReadOnlyList<IDomainEvent> DequeueDomainEvents()
    {
        IDomainEvent[] events = [.. _domainEvents];
        _domainEvents.Clear();
        return events;
    }

    /// <summary>Records a domain event.</summary>
    /// <param name="domainEvent">The event.</param>
    protected void Raise(IDomainEvent domainEvent) => _domainEvents.Add(domainEvent);
}
