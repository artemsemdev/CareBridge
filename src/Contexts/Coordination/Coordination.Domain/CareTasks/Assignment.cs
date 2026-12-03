namespace Coordination.Domain.CareTasks;

/// <summary>The outcome of <see cref="CareTask.Assign"/>.</summary>
/// <param name="AssigneeId">The assignee's subject after the call.</param>
/// <param name="PreviousAssigneeId">The assignee's subject before the call, if the task had one.</param>
/// <param name="Changed">
/// Whether the assignee changed. Assigning a task to its assignee changes nothing and records no event, so a repeated
/// request is harmless.
/// </param>
public sealed record Assignment(string AssigneeId, string? PreviousAssigneeId, bool Changed);
