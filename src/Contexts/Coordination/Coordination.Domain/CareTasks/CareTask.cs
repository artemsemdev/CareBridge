using Coordination.Domain.Common;

namespace Coordination.Domain.CareTasks;

/// <summary>
/// A coordinator's unit of work for a case: a follow-up of a monitoring alert (<see cref="CreateFromAlert"/>) or a task a
/// coordinator created (<see cref="CreateManual"/>), with an assignee, a priority and an SLA due date. Named
/// <c>CareTask</c> so that it never clashes with <see cref="System.Threading.Tasks.Task"/>.
/// </summary>
/// <remarks>
/// <para>
/// <b>Lifecycle</b> (<see cref="TargetStatus"/>, the v0.6 state machine plus Canceled): Open → InProgress
/// (<see cref="Start"/>); InProgress → Completed (<see cref="Complete"/>); Open or InProgress → Deferred
/// (<see cref="Defer"/>); InProgress or Deferred → Open (<see cref="Reopen"/>); Open, InProgress or Deferred → Canceled
/// (<see cref="Cancel"/>). Completed and Canceled are terminal. As in v0.6, an Open task cannot be completed directly (it
/// is started first, which says who works on it) and a Deferred task is reopened before it is worked on again. Any other
/// move returns <see cref="DomainError.InvalidTransition"/> and changes nothing.
/// </para>
/// <para>
/// <b>Assignment.</b> <see cref="Assign"/> sets or changes the assignee (the subject of a coordinator's token) on a task
/// that is not closed. <see cref="Start"/> assigns an unassigned task to the user who starts it. Two resource rules
/// narrow what the permission allows (ADR-018 §3), with <see cref="DomainError.NotPermitted"/>: only the assignee
/// completes a task, and nobody starts a task assigned to someone else, who has to be replaced first.
/// </para>
/// <para>
/// <b>Due date.</b> Every task has one: the SLA of its priority (<see cref="TaskSlaPolicy"/>) from the alert's raise time, a
/// manual task's own date, or the SLA from its creation. A task that is not closed is overdue once its due date has passed
/// (<see cref="IsOverdue"/>), deferred or not.
/// </para>
/// </remarks>
public sealed class CareTask : AggregateRoot
{
    /// <summary>The longest title.</summary>
    public const int MaxTitleLength = 200;

    /// <summary>The longest description.</summary>
    public const int MaxDescriptionLength = 2000;

    /// <summary>The longest assignee subject, the length of the audit columns.</summary>
    public const int MaxAssigneeLength = 256;

    private const string EntityName = "Task";

    /// <summary>The furthest a manual task's due date may be.</summary>
    public static readonly TimeSpan MaxDueAhead = TimeSpan.FromDays(365);

    private CareTask(
        Guid id,
        Guid caseId,
        TaskType type,
        string title,
        string description,
        TaskPriority priority,
        DateTimeOffset dueAt,
        DateTimeOffset openedAt)
        : base(id)
    {
        CaseId = caseId;
        Type = type;
        Title = title;
        Description = description;
        Priority = priority;
        DueAt = dueAt;
        OpenedAt = openedAt;
        Status = CareTaskStatus.Open;
    }

#pragma warning disable CS8618 // The object-relational mapper sets every property when it materializes a task.
    private CareTask()
    {
    }
#pragma warning restore CS8618

    /// <summary>Gets the case the task belongs to.</summary>
    public Guid CaseId { get; }

    /// <summary>Gets why the task exists.</summary>
    public TaskType Type { get; }

    /// <summary>Gets a short title for the queue.</summary>
    public string Title { get; }

    /// <summary>Gets what to do; may be empty. Free text, so it never leaves the context in an event.</summary>
    public string Description { get; }

    /// <summary>Gets how urgent the task is.</summary>
    public TaskPriority Priority { get; }

    /// <summary>Gets where the task stands.</summary>
    public CareTaskStatus Status { get; private set; }

    /// <summary>Gets the monitoring alert the task was created for; <see langword="null"/> for a manual task. Unique among tasks.</summary>
    public Guid? AlertId { get; private init; }

    /// <summary>Gets the care-plan milestone the task satisfies: the missed milestone of a missed-milestone alert.</summary>
    public Guid? MilestoneId { get; private init; }

    /// <summary>Gets the subject (<c>sub</c>) of the user the task is assigned to, if anyone.</summary>
    public string? AssigneeId { get; private set; }

    /// <summary>Gets when the current assignee got the task.</summary>
    public DateTimeOffset? AssignedAt { get; private set; }

    /// <summary>Gets when the task is due.</summary>
    public DateTimeOffset DueAt { get; }

    /// <summary>Gets when the task was created.</summary>
    public DateTimeOffset OpenedAt { get; }

    /// <summary>Gets when the task was last started.</summary>
    public DateTimeOffset? StartedAt { get; private set; }

    /// <summary>Gets when the task was last deferred.</summary>
    public DateTimeOffset? DeferredAt { get; private set; }

    /// <summary>Gets when the task was completed.</summary>
    public DateTimeOffset? CompletedAt { get; private set; }

    /// <summary>Gets the subject of the user who completed the task: its assignee.</summary>
    public string? CompletedBy { get; private set; }

    /// <summary>Gets when the task was canceled.</summary>
    public DateTimeOffset? CanceledAt { get; private set; }

    /// <summary>Gets the subject of the user who canceled the task.</summary>
    public string? CanceledBy { get; private set; }

    /// <summary>Gets a value indicating whether the task is Completed or Canceled and can no longer change.</summary>
    public bool IsClosed => Status is CareTaskStatus.Completed or CareTaskStatus.Canceled;

    /// <summary>
    /// Gets the status an action leads to from a status, or <see langword="null"/> when the action is not allowed there.
    /// This is the task state machine.
    /// </summary>
    /// <param name="from">The current status.</param>
    /// <param name="action">The action.</param>
    /// <returns>The target status, or <see langword="null"/>.</returns>
    public static CareTaskStatus? TargetStatus(CareTaskStatus from, CareTaskAction action) => (from, action) switch
    {
        (CareTaskStatus.Open, CareTaskAction.Start) => CareTaskStatus.InProgress,
        (CareTaskStatus.InProgress, CareTaskAction.Complete) => CareTaskStatus.Completed,
        (CareTaskStatus.Open or CareTaskStatus.InProgress, CareTaskAction.Defer) => CareTaskStatus.Deferred,
        (CareTaskStatus.InProgress or CareTaskStatus.Deferred, CareTaskAction.Reopen) => CareTaskStatus.Open,
        (CareTaskStatus.Open or CareTaskStatus.InProgress or CareTaskStatus.Deferred, CareTaskAction.Cancel) => CareTaskStatus.Canceled,
        _ => null,
    };

    /// <summary>
    /// Creates the follow-up task of a monitoring alert and records <see cref="CareTaskOpened"/>: its type, priority, title
    /// and description from <see cref="AlertTaskPolicy"/>, due the priority's SLA after the alert was raised. A
    /// missed-milestone alert's milestone id is copied onto the task, so its completion can complete the milestone.
    /// Whether the alert should get a task at all is <see cref="AlertTaskPolicy.CreatesTask"/>'s question.
    /// </summary>
    /// <param name="alert">The alert.</param>
    /// <param name="sla">The SLAs.</param>
    /// <param name="now">The current time: when the task is created.</param>
    /// <returns>The task, or <see cref="DomainError.ValidationFailed"/> for an empty id, an undefined kind or severity, or a missed-milestone alert without its milestone.</returns>
    public static Result<CareTask> CreateFromAlert(SourceAlert alert, TaskSlaPolicy sla, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(alert);
        ArgumentNullException.ThrowIfNull(sla);

        if (alert.AlertId == Guid.Empty)
        {
            return new DomainError.ValidationFailed("alertId", "An alert id is required.");
        }

        if (alert.CaseId == Guid.Empty)
        {
            return new DomainError.ValidationFailed("caseId", "A case id is required.");
        }

        if (!Enum.IsDefined(alert.Kind))
        {
            return new DomainError.ValidationFailed("alertType", "The alert type is not a known alert type.");
        }

        if (!Enum.IsDefined(alert.Severity))
        {
            return new DomainError.ValidationFailed("severity", "The severity is not a known severity.");
        }

        Guid? milestoneId = null;
        if (alert.Kind == AlertKind.MissedMilestone)
        {
            if (alert.MilestoneId is not { } id || id == Guid.Empty)
            {
                return new DomainError.ValidationFailed("milestoneId", "A missed-milestone alert must name its milestone.");
            }

            milestoneId = id;
        }

        var priority = AlertTaskPolicy.PriorityFor(alert.Severity);
        var task = new CareTask(
            Guid.CreateVersion7(now),
            alert.CaseId,
            AlertTaskPolicy.TypeFor(alert.Kind),
            AlertTaskPolicy.TitleFor(alert),
            AlertTaskPolicy.DescriptionFor(alert),
            priority,
            sla.DueAt(priority, alert.RaisedAt),
            now)
        {
            AlertId = alert.AlertId,
            MilestoneId = milestoneId,
        };
        task.Raise(new CareTaskOpened(task.Id, now));
        return task;
    }

    /// <summary>
    /// Creates a task a coordinator asked for and records <see cref="CareTaskOpened"/>. It is unassigned until someone
    /// assigns or starts it.
    /// </summary>
    /// <param name="caseId">The case. Never <see cref="Guid.Empty"/>.</param>
    /// <param name="title">The title: 1 to <see cref="MaxTitleLength"/> characters after trimming.</param>
    /// <param name="description">What to do: at most <see cref="MaxDescriptionLength"/> characters after trimming; may be empty.</param>
    /// <param name="priority">How urgent it is.</param>
    /// <param name="dueAt">When it is due: after <paramref name="now"/> and at most <see cref="MaxDueAhead"/> ahead; <see langword="null"/> for the priority's SLA from now.</param>
    /// <param name="sla">The SLAs.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The task, or <see cref="DomainError.ValidationFailed"/> on the first invalid input.</returns>
    public static Result<CareTask> CreateManual(
        Guid caseId,
        string? title,
        string? description,
        TaskPriority priority,
        DateTimeOffset? dueAt,
        TaskSlaPolicy sla,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(sla);

        if (caseId == Guid.Empty)
        {
            return new DomainError.ValidationFailed("caseId", "A case id is required.");
        }

        if (ValidateTitle(title) is { } titleError)
        {
            return titleError;
        }

        if (ValidateDescription(description) is { } descriptionError)
        {
            return descriptionError;
        }

        if (!Enum.IsDefined(priority))
        {
            return new DomainError.ValidationFailed("priority", "The priority is not a known priority.");
        }

        if (ValidateDueAt(dueAt, now) is { } dueError)
        {
            return dueError;
        }

        var task = new CareTask(
            Guid.CreateVersion7(now),
            caseId,
            TaskType.Manual,
            title!.Trim(),
            description?.Trim() ?? string.Empty,
            priority,
            dueAt ?? sla.DueAt(priority, now),
            now);
        task.Raise(new CareTaskOpened(task.Id, now));
        return task;
    }

    /// <summary>Checks a manual task's title.</summary>
    /// <param name="title">The title.</param>
    /// <returns>The error, or <see langword="null"/> when it is valid.</returns>
    public static DomainError.ValidationFailed? ValidateTitle(string? title)
    {
        var trimmed = title?.Trim();
        return string.IsNullOrEmpty(trimmed) || trimmed.Length > MaxTitleLength
            ? new DomainError.ValidationFailed("title", $"A title of 1 to {MaxTitleLength} characters is required.")
            : null;
    }

    /// <summary>Checks a manual task's description.</summary>
    /// <param name="description">The description.</param>
    /// <returns>The error, or <see langword="null"/> when it is valid.</returns>
    public static DomainError.ValidationFailed? ValidateDescription(string? description) =>
        (description?.Trim().Length ?? 0) > MaxDescriptionLength
            ? new DomainError.ValidationFailed("description", $"A description must be at most {MaxDescriptionLength} characters.")
            : null;

    /// <summary>Checks a manual task's due date.</summary>
    /// <param name="dueAt">The due date, or <see langword="null"/> for the SLA.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The error, or <see langword="null"/> when it is valid.</returns>
    public static DomainError.ValidationFailed? ValidateDueAt(DateTimeOffset? dueAt, DateTimeOffset now) => dueAt switch
    {
        null => null,
        { } due when due <= now => new DomainError.ValidationFailed("dueAt", "The due date must be in the future."),
        { } due when due > now + MaxDueAhead => new DomainError.ValidationFailed("dueAt", $"The due date must be at most {MaxDueAhead.Days} days ahead."),
        _ => null,
    };

    /// <summary>Checks an assignee: the subject of a user's token, 1 to <see cref="MaxAssigneeLength"/> characters without white space.</summary>
    /// <param name="assigneeId">The subject.</param>
    /// <returns>The error, or <see langword="null"/> when it is valid.</returns>
    public static DomainError.ValidationFailed? ValidateAssignee(string? assigneeId) =>
        string.IsNullOrEmpty(assigneeId) || assigneeId.Length > MaxAssigneeLength || assigneeId.Any(character => char.IsWhiteSpace(character) || char.IsControl(character))
            ? new DomainError.ValidationFailed("assigneeId", $"An assignee is a user's subject of 1 to {MaxAssigneeLength} characters without white space.")
            : null;

    /// <summary>Returns whether the task is overdue: not closed and past its due date.</summary>
    /// <param name="now">The current time.</param>
    /// <returns><see langword="true"/> when it is overdue.</returns>
    public bool IsOverdue(DateTimeOffset now) => !IsClosed && DueAt < now;

    /// <summary>
    /// Assigns the task to a user, or to another user, and records <see cref="CareTaskAssigned"/>. Assigning it to its
    /// current assignee changes nothing. Its status stays as it is: an InProgress task moves to the new assignee as it is.
    /// </summary>
    /// <param name="assigneeId">The subject of the user who gets the task.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The assignment, <see cref="DomainError.ValidationFailed"/> on <c>assigneeId</c>, or <see cref="DomainError.InvalidTransition"/> once the task is closed.</returns>
    public Result<Assignment> Assign(string? assigneeId, DateTimeOffset now)
    {
        if (ValidateAssignee(assigneeId) is { } invalid)
        {
            return invalid;
        }

        if (IsClosed)
        {
            return new DomainError.InvalidTransition(EntityName, Id, Status.ToString(), "Assign");
        }

        var previous = AssigneeId;
        if (string.Equals(previous, assigneeId, StringComparison.Ordinal))
        {
            return new Assignment(assigneeId!, previous, Changed: false);
        }

        AssigneeId = assigneeId;
        AssignedAt = now;
        Raise(new CareTaskAssigned(Id, assigneeId!, previous, now));
        return new Assignment(assigneeId!, previous, Changed: true);
    }

    /// <summary>
    /// Starts the task: Open → InProgress. An unassigned task is assigned to <paramref name="actor"/> first
    /// (<see cref="CareTaskAssigned"/>); a task assigned to someone else is refused with
    /// <see cref="DomainError.NotPermitted"/> until it is reassigned.
    /// </summary>
    /// <param name="actor">The subject of the user who starts it, from the validated token.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The transition, or why it was refused.</returns>
    public Result<Transition<CareTaskStatus>> Start(string actor, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actor);

        if (TargetStatus(Status, CareTaskAction.Start) is not { } target)
        {
            return Refused(CareTaskAction.Start);
        }

        if (AssigneeId is { } assignee && !string.Equals(assignee, actor, StringComparison.Ordinal))
        {
            return new DomainError.NotPermitted(
                "task.assigned-to-another",
                $"Task {Id} is assigned to someone else. Reassign it before starting it.");
        }

        if (AssigneeId is null && Assign(actor, now).Error is { } error)
        {
            return error;
        }

        StartedAt = now;
        return Move(target, now);
    }

    /// <summary>
    /// Completes the task: InProgress → Completed, recording who and when. Only the assignee completes a task
    /// (<see cref="DomainError.NotPermitted"/> for anyone else). Its <see cref="CareTaskStatusChanged"/> publishes
    /// <c>task-completed</c> with the alert and milestone ids.
    /// </summary>
    /// <param name="actor">The subject of the user who completes it, from the validated token.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The transition, or why it was refused.</returns>
    public Result<Transition<CareTaskStatus>> Complete(string actor, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actor);

        if (TargetStatus(Status, CareTaskAction.Complete) is not { } target)
        {
            return Refused(CareTaskAction.Complete);
        }

        if (!string.Equals(AssigneeId, actor, StringComparison.Ordinal))
        {
            return new DomainError.NotPermitted(
                "task.only-assignee-completes",
                $"Only the assignee completes task {Id}. Reassign it to complete it.");
        }

        CompletedAt = now;
        CompletedBy = actor;
        return Move(target, now);
    }

    /// <summary>Defers the task: Open or InProgress → Deferred. The assignee stays.</summary>
    /// <param name="actor">The subject of the user who defers it.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The transition, or <see cref="DomainError.InvalidTransition"/>.</returns>
    public Result<Transition<CareTaskStatus>> Defer(string actor, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actor);

        if (TargetStatus(Status, CareTaskAction.Defer) is not { } target)
        {
            return Refused(CareTaskAction.Defer);
        }

        DeferredAt = now;
        return Move(target, now);
    }

    /// <summary>Puts the task back in the queue: InProgress or Deferred → Open. The assignee stays.</summary>
    /// <param name="actor">The subject of the user who reopens it.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The transition, or <see cref="DomainError.InvalidTransition"/>.</returns>
    public Result<Transition<CareTaskStatus>> Reopen(string actor, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actor);

        return TargetStatus(Status, CareTaskAction.Reopen) is { } target ? Move(target, now) : Refused(CareTaskAction.Reopen);
    }

    /// <summary>Cancels the task: Open, InProgress or Deferred → Canceled, recording who and when.</summary>
    /// <param name="actor">The subject of the user who cancels it.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The transition, or <see cref="DomainError.InvalidTransition"/>.</returns>
    public Result<Transition<CareTaskStatus>> Cancel(string actor, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actor);

        if (TargetStatus(Status, CareTaskAction.Cancel) is not { } target)
        {
            return Refused(CareTaskAction.Cancel);
        }

        CanceledAt = now;
        CanceledBy = actor;
        return Move(target, now);
    }

    /// <summary>Applies a lifecycle action: the entry point of the API's command runner.</summary>
    /// <param name="action">The action.</param>
    /// <param name="actor">The subject of the user who acts.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The transition, or why it was refused.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The action is not defined.</exception>
    public Result<Transition<CareTaskStatus>> Apply(CareTaskAction action, string actor, DateTimeOffset now) => action switch
    {
        CareTaskAction.Start => Start(actor, now),
        CareTaskAction.Complete => Complete(actor, now),
        CareTaskAction.Defer => Defer(actor, now),
        CareTaskAction.Reopen => Reopen(actor, now),
        CareTaskAction.Cancel => Cancel(actor, now),
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, "Not a task action."),
    };

    private Transition<CareTaskStatus> Move(CareTaskStatus target, DateTimeOffset now)
    {
        var from = Status;
        Status = target;
        Raise(new CareTaskStatusChanged(Id, from, target, now));
        return new Transition<CareTaskStatus>(from, target);
    }

    private DomainError.InvalidTransition Refused(CareTaskAction action) =>
        new(EntityName, Id, Status.ToString(), action.ToString());
}
