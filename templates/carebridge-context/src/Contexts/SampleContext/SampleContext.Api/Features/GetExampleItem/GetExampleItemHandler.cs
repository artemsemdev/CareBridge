using SampleContext.Api.Infrastructure;

namespace SampleContext.Api.Features.GetExampleItem;

/// <summary>Loads an example item and maps it to the response, or returns <see langword="null"/> when it does not exist.</summary>
internal sealed class GetExampleItemHandler(ExampleItemStore store)
{
    public GetExampleItemResponse? Handle(Guid id)
    {
        var item = store.Find(id);

        return item is null
            ? null
            : new GetExampleItemResponse(item.Id, item.Title, item.Status.ToString(), item.OpenedAt, item.ClosedAt);
    }
}
