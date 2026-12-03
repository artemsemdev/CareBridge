using CareBridge.BuildingBlocks.Api.Concurrency;
using CareBridge.BuildingBlocks.Messaging;
using Coordination.Api.Infrastructure.Persistence;
using Coordination.Api.Infrastructure.Telemetry;
using Coordination.Domain.CareTasks;
using Coordination.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace Coordination.Api.Features.Shared;

/// <summary>
/// Runs one command on a task under optimistic concurrency, the same steps for the five lifecycle commands and for
/// assignment:
/// <list type="number">
///   <item>loads the task (<see cref="TaskCommandResult.NotFound"/>) and compares the client's entity tag with its version
///   (<see cref="TaskCommandResult.PreconditionRequired"/>, <see cref="TaskCommandResult.Stale"/>);</item>
///   <item>applies the command; the aggregate refuses a move its status does not allow (a <c>409</c>) or one a rule about
///   the task forbids the caller (a <c>403</c>), both <see cref="TaskCommandResult.Refused"/>;</item>
///   <item>stages the task's integration events in the outbox and commits both in one transaction. EF Core checks the
///   row's <c>xmin</c>, so a change that slipped in between the load and the save is stale as well, and nothing is saved
///   or published.</item>
/// </list>
/// </summary>
/// <param name="db">The context.</param>
/// <param name="events">The outbox publisher.</param>
/// <param name="unitOfWork">Commits the task and the outbox.</param>
/// <param name="metrics">The context's metrics.</param>
/// <param name="clock">The clock, at the database's precision.</param>
internal sealed class TaskCommandRunner(
    CoordinationDbContext db,
    IIntegrationEventPublisher events,
    IUnitOfWork unitOfWork,
    CoordinationMetrics metrics,
    TimeProvider clock)
{
    /// <summary>Runs a command.</summary>
    /// <param name="id">The task.</param>
    /// <param name="operation">The command's name, for the span: <c>StartTask</c>, <c>AssignTask</c> and so on.</param>
    /// <param name="checkIfMatch">Compares the client's entity tag with the task's current one.</param>
    /// <param name="apply">Applies the command to the task at the current time; returns why it was refused, if it was.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>What happened.</returns>
    public async Task<TaskCommandResult> RunAsync(
        Guid id,
        string operation,
        Func<string, IfMatchResult> checkIfMatch,
        Func<CareTask, DateTimeOffset, DomainError?> apply,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(checkIfMatch);
        ArgumentNullException.ThrowIfNull(apply);

        using var activity = CoordinationTelemetry.ActivitySource.StartActivity(operation);
        activity?.SetTag(CoordinationTelemetry.TaskIdAttribute, id);

        var task = await db.Tasks.SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        if (task is null)
        {
            return new TaskCommandResult.NotFound();
        }

        var current = EntityTags.FromVersion(db.VersionOf(task));
        switch (checkIfMatch(current))
        {
            case IfMatchResult.Missing:
                return new TaskCommandResult.PreconditionRequired();
            case IfMatchResult.Failed:
                return new TaskCommandResult.Stale(current);
        }

        var now = clock.GetUtcNow();
        if (apply(task, now) is { } error)
        {
            return new TaskCommandResult.Refused(error, current);
        }

        var domainEvents = task.DequeueDomainEvents();
        await events.PublishAllAsync(IntegrationEventMapper.Map(task, domainEvents), cancellationToken);
        try
        {
            await unitOfWork.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Someone changed the task after it was loaded; nothing was saved or published. Report the version the client
            // read, which is no longer current.
            db.ChangeTracker.Clear();
            return new TaskCommandResult.Stale(current);
        }

        foreach (var changed in domainEvents.OfType<CareTaskStatusChanged>())
        {
            metrics.Transitioned(ActionOf(changed));
        }

        metrics.Assigned(domainEvents.OfType<CareTaskAssigned>().Count());
        return new TaskCommandResult.Changed(TaskResponse.From(task, db.VersionOf(task), now));
    }

    private static CareTaskAction ActionOf(CareTaskStatusChanged changed) => changed.To switch
    {
        CareTaskStatus.InProgress => CareTaskAction.Start,
        CareTaskStatus.Completed => CareTaskAction.Complete,
        CareTaskStatus.Deferred => CareTaskAction.Defer,
        CareTaskStatus.Open => CareTaskAction.Reopen,
        _ => CareTaskAction.Cancel,
    };
}

/// <summary>What <see cref="TaskCommandRunner"/> did. Each endpoint maps a case to one response.</summary>
internal abstract record TaskCommandResult
{
    private TaskCommandResult()
    {
    }

    /// <summary>The command succeeded; the task's new representation, whose <c>etag</c> is its new version.</summary>
    /// <param name="Task">The task after the command.</param>
    public sealed record Changed(TaskResponse Task) : TaskCommandResult;

    /// <summary>The task does not exist: <c>404</c>.</summary>
    public sealed record NotFound : TaskCommandResult;

    /// <summary>The request has no <c>If-Match</c>: <c>428</c>.</summary>
    public sealed record PreconditionRequired : TaskCommandResult;

    /// <summary>The entity tag is not the task's current version: <c>412</c>.</summary>
    /// <param name="CurrentEntityTag">The version the task had when it was loaded.</param>
    public sealed record Stale(string CurrentEntityTag) : TaskCommandResult;

    /// <summary>The domain refused the command: <c>400</c>, <c>403</c> or <c>409</c> (<see cref="DomainProblems"/>).</summary>
    /// <param name="Error">Why.</param>
    /// <param name="CurrentEntityTag">The task's version, unchanged.</param>
    public sealed record Refused(DomainError Error, string CurrentEntityTag) : TaskCommandResult;
}
