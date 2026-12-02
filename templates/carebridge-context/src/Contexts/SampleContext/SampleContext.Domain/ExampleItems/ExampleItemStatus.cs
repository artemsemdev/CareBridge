namespace SampleContext.Domain.ExampleItems;

/// <summary>The lifecycle states of an <see cref="ExampleItem"/>.</summary>
public enum ExampleItemStatus
{
    /// <summary>The item is open and can be changed.</summary>
    Open,

    /// <summary>The item is closed. This is a terminal state.</summary>
    Closed,
}
