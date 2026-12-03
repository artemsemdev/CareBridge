using Coordination.Api.Features.Shared;
using Coordination.Api.Features.TaskSettings;
using Coordination.Api.Infrastructure.Persistence;
using Coordination.Api.Infrastructure.Telemetry;
using Coordination.Domain.CareTasks;
using Coordination.Domain.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Wolverine;

namespace Coordination.Api.Features.CreateAlertTasks;

/// <summary>
/// Creates the follow-up task of a monitoring alert, at most once per alert, on the Wolverine handler's context and in its
/// transaction (<see cref="AlertRaisedHandler"/>). The task's <c>task-created</c> is returned as a cascading message, so it
/// commits with the task, the inbox row and nothing else.
/// </summary>
/// <remarks>
/// <para>
/// <b>Which alerts.</b> An alert gets a task when its severity is at least <see cref="TaskOptions.MinimumAlertSeverity"/>
/// (Low by default: every alert, as in v0.6; <see cref="AlertTaskPolicy.CreatesTask"/>).
/// </para>
/// <para>
/// <b>De-duplication</b> is the alert id: a task that already names the alert, in any status, means the event was
/// delivered before (or published twice), and nothing changes. The unique index <c>ux_care_tasks_alert_id</c> makes it
/// race-safe: of two concurrent deliveries one commits, the other's save fails and its retry finds the task.
/// </para>
/// </remarks>
/// <param name="options">The task settings.</param>
/// <param name="metrics">The context's metrics.</param>
public sealed class AlertTaskCreation(IOptions<TaskOptions> options, CoordinationMetrics metrics)
{
    /// <summary>Creates the alert's task unless the alert is below the minimum severity or has its task already.</summary>
    /// <param name="db">The handler's context, in its transaction.</param>
    /// <param name="alert">The alert.</param>
    /// <param name="now">The current time.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>What happened, and the messages to cascade (none unless a task was created).</returns>
    public async Task<AlertTaskOutcome> CreateAsync(
        CoordinationDbContext db,
        SourceAlert alert,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(alert);

        var outgoing = new OutgoingMessages();
        var settings = options.Value;
        if (Enum.IsDefined(alert.Severity) && !AlertTaskPolicy.CreatesTask(alert.Severity, settings.MinimumAlertSeverity))
        {
            return new AlertTaskOutcome(AlertTaskDecision.BelowMinimumSeverity, null, null, outgoing);
        }

        var existing = await db.Tasks.AsNoTracking()
            .Where(task => task.AlertId == alert.AlertId)
            .Select(task => (Guid?)task.Id)
            .SingleOrDefaultAsync(cancellationToken);
        if (existing is { } existingId)
        {
            return new AlertTaskOutcome(AlertTaskDecision.AlreadyCreated, existingId, null, outgoing);
        }

        switch (CareTask.CreateFromAlert(alert, settings.Sla, now))
        {
            case CareTask task:
                db.Tasks.Add(task);
                foreach (var integrationEvent in IntegrationEventMapper.Map(task, task.DequeueDomainEvents()))
                {
                    outgoing.Add(integrationEvent);
                }

                await db.SaveChangesAsync(cancellationToken);
                metrics.Created(task);
                return new AlertTaskOutcome(AlertTaskDecision.Created, task.Id, null, outgoing);

            case DomainError error:
                return new AlertTaskOutcome(AlertTaskDecision.Refused, null, error, outgoing);
        }

        throw new System.Diagnostics.UnreachableException("Result<CareTask> has two cases.");
    }
}

/// <summary>What <see cref="AlertTaskCreation.CreateAsync"/> decided.</summary>
public enum AlertTaskDecision
{
    /// <summary>The alert's task was created.</summary>
    Created,

    /// <summary>The alert has its task already: a redelivery or a duplicate.</summary>
    AlreadyCreated,

    /// <summary>The alert is less severe than <see cref="TaskOptions.MinimumAlertSeverity"/>.</summary>
    BelowMinimumSeverity,

    /// <summary>The event breaks the producer's contract: no task can be created from it.</summary>
    Refused,
}

/// <summary>What <see cref="AlertTaskCreation.CreateAsync"/> did.</summary>
/// <param name="Decision">What it decided.</param>
/// <param name="TaskId">The alert's task: the new one, or the one created before.</param>
/// <param name="Error">Why the domain refused the task, if it did.</param>
/// <param name="Outgoing">The messages to cascade: <c>task-created</c>, or none.</param>
public sealed record AlertTaskOutcome(AlertTaskDecision Decision, Guid? TaskId, DomainError? Error, OutgoingMessages Outgoing);
