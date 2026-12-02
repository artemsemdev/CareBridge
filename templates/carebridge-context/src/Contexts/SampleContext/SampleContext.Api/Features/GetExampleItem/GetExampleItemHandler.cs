using Microsoft.EntityFrameworkCore;
using SampleContext.Api.Infrastructure.Persistence;

namespace SampleContext.Api.Features.GetExampleItem;

/// <summary>Loads an example item and maps it to the response, or returns <see langword="null"/> when it does not exist.</summary>
internal sealed class GetExampleItemHandler(SampleContextDbContext db)
{
    public async Task<GetExampleItemResponse?> HandleAsync(Guid id, CancellationToken cancellationToken)
    {
        var item = await db.ExampleItems.AsNoTracking().SingleOrDefaultAsync(item => item.Id == id, cancellationToken);

        return item is null
            ? null
            : new GetExampleItemResponse(item.Id, item.Title, item.Status.ToString(), item.OpenedAt, item.ClosedAt);
    }
}
