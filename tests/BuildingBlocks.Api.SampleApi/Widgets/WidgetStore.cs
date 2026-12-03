using System.Collections.Concurrent;

namespace BuildingBlocks.Api.SampleApi.Widgets;

/// <summary>A synthetic widget, the sample resource of the test host.</summary>
internal sealed class Widget(long number, string name, string code, int quantity)
{
    public long Number { get; } = number;

    public string Name { get; private set; } = name;

    public string Code { get; } = code;

    public int Quantity { get; } = quantity;

    public bool Archived { get; set; }

    /// <summary>Gets the version, which every rename increments: the widget's entity tag.</summary>
    public ulong Version { get; private set; } = 1;

    public void Rename(string name)
    {
        Name = name;
        Version++;
    }
}

/// <summary>An in-memory widget store that counts how often the create handler ran.</summary>
internal sealed class WidgetStore
{
    private readonly ConcurrentDictionary<long, Widget> _widgets = new();
    private long _lastNumber;
    private int _createCalls;

    public int CreateCalls => Volatile.Read(ref _createCalls);

    public Widget Add(string name, string code, int quantity)
    {
        Interlocked.Increment(ref _createCalls);
        var widget = new Widget(Interlocked.Increment(ref _lastNumber), name, code, quantity);
        _widgets[widget.Number] = widget;
        return widget;
    }

    public Widget? Find(long number) => _widgets.GetValueOrDefault(number);

    public async Task<bool> CodeExistsAsync(string code, CancellationToken cancellationToken)
    {
        // Stands in for a database query, so the async validation path really awaits.
        await Task.Yield();
        cancellationToken.ThrowIfCancellationRequested();
        return _widgets.Values.Any(widget => string.Equals(widget.Code, code, StringComparison.OrdinalIgnoreCase));
    }

    public IReadOnlyList<Widget> ListAfter(long? afterNumber, bool archived, int take) =>
        [.. _widgets.Values
            .Where(widget => widget.Archived == archived && (afterNumber is null || widget.Number > afterNumber))
            .OrderBy(widget => widget.Number)
            .Take(take)];
}
