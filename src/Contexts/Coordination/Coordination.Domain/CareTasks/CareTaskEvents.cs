using Coordination.Domain.Common;

namespace Coordination.Domain.CareTasks;

/// <summary>A task was created: from an alert, or by a coordinator.</summary>
/// <param name="TaskId">The task.</param>
/// <param name="OccurredAt">When it was created.</param>
public sealed record CareTaskOpened(Guid TaskId, DateTimeOffset OccurredAt) : IDomainEvent;

/// <summary>A task got a new assignee: assigned, reassigned, or taken by the user who started it.</summary>
/// <param name="TaskId">The task.</param>
/// <param name="AssigneeId">The new assignee's subject (<c>sub</c>).</param>
/// <param name="PreviousAssigneeId">The previous assignee's subject, if the task had one.</param>
/// <param name="OccurredAt">When it was assigned.</param>
public sealed record CareTaskAssigned(Guid TaskId, string AssigneeId, string? PreviousAssigneeId, DateTimeOffset OccurredAt) : IDomainEvent;

/// <summary>A task's status changed; a change to Completed also publishes <c>task-completed</c>.</summary>
/// <param name="TaskId">The task.</param>
/// <param name="From">The status before.</param>
/// <param name="To">The status after.</param>
/// <param name="OccurredAt">When it changed.</param>
public sealed record CareTaskStatusChanged(Guid TaskId, CareTaskStatus From, CareTaskStatus To, DateTimeOffset OccurredAt) : IDomainEvent;
