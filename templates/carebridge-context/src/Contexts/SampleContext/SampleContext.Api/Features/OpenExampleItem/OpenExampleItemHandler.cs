using SampleContext.Api.Infrastructure;
using SampleContext.Domain.ExampleItems;

namespace SampleContext.Api.Features.OpenExampleItem;

/// <summary>
/// Opens an example item: runs the domain factory, stores the aggregate and maps it to the response.
/// Becomes asynchronous once the store is an EF Core DbContext (#38) and publishes
/// <c>ExampleItemOpened</c> through the outbox once messaging lands (#39).
/// </summary>
internal sealed class OpenExampleItemHandler(ExampleItemStore store, TimeProvider timeProvider)
{
    public OpenExampleItemResponse Handle(OpenExampleItemRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var item = ExampleItem.Open(request.Title!, timeProvider.GetUtcNow());
        store.Add(item);

        return new OpenExampleItemResponse(item.Id, item.Title, item.Status.ToString(), item.OpenedAt);
    }
}
