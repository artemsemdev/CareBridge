using System.Collections.Concurrent;
using SampleContext.Domain.ExampleItems;

namespace SampleContext.Api.Infrastructure;

/// <summary>
/// An in-memory store for <see cref="ExampleItem"/> aggregates, so the generated context runs without a database.
/// Replace it with an EF Core DbContext from the data building block (#38).
/// </summary>
internal sealed class ExampleItemStore
{
    private readonly ConcurrentDictionary<Guid, ExampleItem> _items = new();

    public void Add(ExampleItem item)
    {
        ArgumentNullException.ThrowIfNull(item);

        if (!_items.TryAdd(item.Id, item))
        {
            throw new InvalidOperationException($"Example item {item.Id} already exists.");
        }
    }

    public ExampleItem? Find(Guid id) => _items.GetValueOrDefault(id);
}
