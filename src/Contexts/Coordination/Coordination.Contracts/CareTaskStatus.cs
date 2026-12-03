namespace Coordination.Contracts;

/// <summary>
/// Where a coordination task stands, written as its member name. Named <c>CareTaskStatus</c> so that it never clashes
/// with <see cref="System.Threading.Tasks.TaskStatus"/>. Adding, removing or renaming a value is a breaking change of
/// every event that uses it (a new event version).
/// </summary>
public enum CareTaskStatus
{
    /// <summary>In the work queue, not being worked on.</summary>
    Open,

    /// <summary>Its assignee is working on it.</summary>
    InProgress,

    /// <summary>Done (terminal).</summary>
    Completed,

    /// <summary>Put aside until it is reopened.</summary>
    Deferred,

    /// <summary>No longer needed (terminal).</summary>
    Canceled,
}
