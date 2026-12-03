using CareBridge.BuildingBlocks.Api.Concurrency;
using CareBridge.BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Monitoring.Api.Features.RaiseAlerts;
using Monitoring.Api.Infrastructure.Persistence;
using Monitoring.Api.Infrastructure.Telemetry;
using Monitoring.Domain.Alerts;
using Monitoring.Domain.Common;

namespace Monitoring.Api.Features.Shared;

/// <summary>
/// Runs one triage command on an alert under optimistic concurrency, the same steps for acknowledge, resolve and every
/// item of a batch acknowledge:
/// <list type="number">
///   <item>loads the alert (<see cref="AlertCommandResult.NotFound"/>) and compares the client's entity tag with its
///   version (<see cref="AlertCommandResult.PreconditionRequired"/>, <see cref="AlertCommandResult.Stale"/>);</item>
///   <item>applies the command; the aggregate refuses a transition its status does not allow
///   (<see cref="AlertCommandResult.Refused"/>, a <c>409</c>);</item>
///   <item>stages the alert's integration event in the outbox and commits both in one transaction. EF Core checks the
///   row's <c>xmin</c>, so a change that slipped in between the load and the save is stale as well, and nothing is saved
///   or published.</item>
/// </list>
/// </summary>
/// <param name="db">The context.</param>
/// <param name="events">The outbox publisher.</param>
/// <param name="unitOfWork">Commits the alert and the outbox.</param>
/// <param name="metrics">The context's metrics.</param>
/// <param name="clock">The clock, at the database's precision.</param>
/// <param name="options">The alert settings: the SLA behind <c>escalationDueAt</c>.</param>
internal sealed class AlertCommandRunner(
    MonitoringDbContext db,
    IIntegrationEventPublisher events,
    IUnitOfWork unitOfWork,
    MonitoringMetrics metrics,
    TimeProvider clock,
    IOptions<AlertOptions> options)
{
    /// <summary>Runs a command.</summary>
    /// <param name="id">The alert.</param>
    /// <param name="action">The command, for the span and the metric.</param>
    /// <param name="checkIfMatch">Compares the client's entity tag with the alert's current one.</param>
    /// <param name="apply">Applies the command to the alert at the current time.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>What happened.</returns>
    public async Task<AlertCommandResult> RunAsync(
        Guid id,
        AlertAction action,
        Func<string, IfMatchResult> checkIfMatch,
        Func<Alert, DateTimeOffset, Result<Transition<AlertStatus>>> apply,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(checkIfMatch);
        ArgumentNullException.ThrowIfNull(apply);

        using var activity = MonitoringTelemetry.ActivitySource.StartActivity(action + "Alert");
        activity?.SetTag(MonitoringTelemetry.AlertIdAttribute, id);

        var alert = await db.Alerts.SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        if (alert is null)
        {
            return new AlertCommandResult.NotFound();
        }

        var current = EntityTags.FromVersion(db.VersionOf(alert));
        switch (checkIfMatch(current))
        {
            case IfMatchResult.Missing:
                return new AlertCommandResult.PreconditionRequired();
            case IfMatchResult.Failed:
                return new AlertCommandResult.Stale(current);
        }

        if (apply(alert, clock.GetUtcNow()).Error is { } error)
        {
            return new AlertCommandResult.Refused(error, current);
        }

        await events.PublishAllAsync(IntegrationEventMapper.MapAlert(alert, alert.DequeueDomainEvents()), cancellationToken);
        try
        {
            await unitOfWork.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Someone changed the alert after it was loaded (a colleague, the escalation, a repeat hit); nothing was saved
            // or published. Report the version the client read, which is no longer current.
            db.ChangeTracker.Clear();
            return new AlertCommandResult.Stale(current);
        }

        metrics.Transitioned(action);
        return new AlertCommandResult.Changed(AlertResponse.From(alert, db.VersionOf(alert), options.Value.CriticalAcknowledgementSla));
    }
}

/// <summary>What <see cref="AlertCommandRunner"/> did. Each endpoint maps a case to one response.</summary>
internal abstract record AlertCommandResult
{
    private AlertCommandResult()
    {
    }

    /// <summary>The alert changed; its new representation, whose <c>etag</c> is its new version.</summary>
    /// <param name="Alert">The alert after the command.</param>
    public sealed record Changed(AlertResponse Alert) : AlertCommandResult;

    /// <summary>The alert does not exist: <c>404</c>.</summary>
    public sealed record NotFound : AlertCommandResult;

    /// <summary>The request has no <c>If-Match</c>: <c>428</c>.</summary>
    public sealed record PreconditionRequired : AlertCommandResult;

    /// <summary>The entity tag is not the alert's current version: <c>412</c>.</summary>
    /// <param name="CurrentEntityTag">The version the alert had when it was loaded.</param>
    public sealed record Stale(string CurrentEntityTag) : AlertCommandResult;

    /// <summary>The alert's status does not allow the command: <c>409</c>.</summary>
    /// <param name="Error">Why.</param>
    /// <param name="CurrentEntityTag">The alert's version, unchanged.</param>
    public sealed record Refused(DomainError Error, string CurrentEntityTag) : AlertCommandResult;
}
