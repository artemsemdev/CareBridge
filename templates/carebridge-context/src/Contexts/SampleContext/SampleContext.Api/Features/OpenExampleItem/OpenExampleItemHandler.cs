using CareBridge.BuildingBlocks.Messaging;
using SampleContext.Api.Infrastructure.Persistence;
using SampleContext.Api.Infrastructure.Telemetry;
using SampleContext.Contracts;
using SampleContext.Domain.ExampleItems;

namespace SampleContext.Api.Features.OpenExampleItem;

/// <summary>
/// Opens an example item: runs the domain factory, stores the aggregate, publishes <see cref="ExampleItemOpened"/>
/// through the transactional outbox and maps the aggregate to the response.
/// </summary>
/// <remarks>
/// <see cref="IIntegrationEventPublisher.PublishAsync{TEvent}"/> only stages the event. <see cref="IUnitOfWork.CommitAsync"/>
/// saves the item and the outbox row in one transaction, then hands the event to Service Bus: if the transaction fails,
/// nothing is published; if the broker is down, the event waits in the outbox (docs/developer/messaging.md, section 3).
/// </remarks>
internal sealed class OpenExampleItemHandler(
    SampleContextDbContext db,
    IIntegrationEventPublisher events,
    IUnitOfWork unitOfWork,
    SampleContextMetrics metrics,
    TimeProvider timeProvider)
{
    public async Task<OpenExampleItemResponse> HandleAsync(OpenExampleItemRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var activity = SampleContextTelemetry.ActivitySource.StartActivity("OpenExampleItem");

        var item = ExampleItem.Open(request.Title!, timeProvider.GetUtcNow());
        activity?.SetTag(SampleContextTelemetry.ExampleItemIdAttribute, item.Id);
        db.ExampleItems.Add(item);

        await events.PublishAsync(new ExampleItemOpened(item.Id, item.OpenedAt), cancellationToken);
        await unitOfWork.CommitAsync(cancellationToken);

        metrics.ExampleItemOpened();
        return new OpenExampleItemResponse(item.Id, item.Title, item.Status.ToString(), item.OpenedAt);
    }
}
