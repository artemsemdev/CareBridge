namespace Data.Sample.Persistence;

/// <summary>
/// The sample entity. It knows nothing about persistence: the audit columns and the <c>xmin</c> concurrency token
/// are shadow properties added by the data building block's conventions.
/// </summary>
public sealed class SampleItem
{
    /// <summary>Gets or sets the identifier.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the display name.</summary>
    public required string Name { get; set; }

    /// <summary>Gets or sets the status, stored as its name.</summary>
    public SampleItemStatus Status { get; set; }

    /// <summary>Gets or sets the optional priority, stored as its name.</summary>
    public SampleItemPriority? Priority { get; set; }

    /// <summary>Gets or sets when the item is due, stored in UTC.</summary>
    public DateTimeOffset DueAt { get; set; }

    /// <summary>Gets or sets when the item was completed, if it was.</summary>
    public DateTimeOffset? CompletedAt { get; set; }
}

/// <summary>Status of a <see cref="SampleItem"/>.</summary>
public enum SampleItemStatus
{
    /// <summary>Not started.</summary>
    Open = 1,

    /// <summary>Being worked on.</summary>
    InProgress = 2,

    /// <summary>Done.</summary>
    Completed = 3,
}

/// <summary>Priority of a <see cref="SampleItem"/>.</summary>
public enum SampleItemPriority
{
    /// <summary>Can wait.</summary>
    Low = 1,

    /// <summary>Needs attention soon.</summary>
    High = 2,
}
