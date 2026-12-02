namespace CareBridge.BuildingBlocks.Messaging;

/// <summary>
/// Commits the context's pending <c>DbContext</c> changes and the integration events staged with
/// <see cref="IIntegrationEventPublisher"/> in one database transaction, then hands the events to the sender
/// (ADR-016 §4).
/// </summary>
public interface IUnitOfWork
{
    /// <summary>Saves the changes and the staged events atomically, then flushes the outbox.</summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the transaction is committed.</returns>
    /// <exception cref="Microsoft.EntityFrameworkCore.DbUpdateException">
    /// The transaction failed and was rolled back; no event is published.
    /// </exception>
    Task CommitAsync(CancellationToken cancellationToken = default);
}
