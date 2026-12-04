using CareBridge.BuildingBlocks.Api.Concurrency;
using CareBridge.BuildingBlocks.Messaging;
using Coordination.Api.Features.AppointmentSettings;
using Coordination.Api.Features.DetectMissedAppointments;
using Coordination.Api.Infrastructure.Persistence;
using Coordination.Api.Infrastructure.Telemetry;
using Coordination.Domain.Appointments;
using Coordination.Domain.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Coordination.Api.Features.Shared;

/// <summary>
/// Runs one lifecycle command on an appointment under optimistic concurrency, the same steps for <c>:book</c>,
/// <c>:complete</c>, <c>:cancel</c> and <c>:markNoShow</c>:
/// <list type="number">
///   <item>loads the appointment (<see cref="AppointmentCommandResult.NotFound"/>) and compares the client's entity tag
///   with its version (<see cref="AppointmentCommandResult.PreconditionRequired"/>,
///   <see cref="AppointmentCommandResult.Stale"/>);</item>
///   <item>applies the command; the aggregate refuses a move its status does not allow, or a booking whose start has
///   passed (a <c>409</c>), as <see cref="AppointmentCommandResult.Refused"/>;</item>
///   <item>stages the appointment's integration events and, for a booking, its missed-appointment check
///   (<see cref="MissedAppointmentQueue"/>) in the outbox, and commits them with the appointment in one transaction. EF
///   Core checks the row's <c>xmin</c>, so a change that slipped in between the load and the save is stale as well, and
///   nothing is saved, published or scheduled.</item>
/// </list>
/// </summary>
/// <param name="db">The context.</param>
/// <param name="events">The outbox publisher.</param>
/// <param name="missedChecks">Schedules the missed-appointment check of a booking.</param>
/// <param name="unitOfWork">Commits the appointment and the outbox.</param>
/// <param name="options">The appointment settings: the grace period.</param>
/// <param name="metrics">The context's metrics.</param>
/// <param name="clock">The clock, at the database's precision.</param>
internal sealed class AppointmentCommandRunner(
    CoordinationDbContext db,
    IIntegrationEventPublisher events,
    MissedAppointmentQueue missedChecks,
    IUnitOfWork unitOfWork,
    IOptions<AppointmentOptions> options,
    CoordinationMetrics metrics,
    TimeProvider clock)
{
    /// <summary>Runs a command.</summary>
    /// <param name="id">The appointment.</param>
    /// <param name="action">The action.</param>
    /// <param name="actor">The subject of the user who acts, from the validated token.</param>
    /// <param name="checkIfMatch">Compares the client's entity tag with the appointment's current one.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>What happened.</returns>
    public async Task<AppointmentCommandResult> RunAsync(
        Guid id,
        AppointmentAction action,
        string actor,
        Func<string, IfMatchResult> checkIfMatch,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actor);
        ArgumentNullException.ThrowIfNull(checkIfMatch);

        using var activity = CoordinationTelemetry.ActivitySource.StartActivity(action + "Appointment");
        activity?.SetTag(CoordinationTelemetry.AppointmentIdAttribute, id);

        var appointment = await db.Appointments.SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        if (appointment is null)
        {
            return new AppointmentCommandResult.NotFound();
        }

        var current = EntityTags.FromVersion(db.VersionOf(appointment));
        switch (checkIfMatch(current))
        {
            case IfMatchResult.Missing:
                return new AppointmentCommandResult.PreconditionRequired();
            case IfMatchResult.Failed:
                return new AppointmentCommandResult.Stale(current);
        }

        var now = clock.GetUtcNow();
        if (appointment.Apply(action, actor, options.Value.Policy, now).Error is { } error)
        {
            return new AppointmentCommandResult.Refused(error, current);
        }

        var domainEvents = appointment.DequeueDomainEvents();
        await events.PublishAllAsync(IntegrationEventMapper.Map(appointment, domainEvents), cancellationToken);
        if (action == AppointmentAction.Book)
        {
            await missedChecks.ScheduleAsync(appointment, cancellationToken);
        }

        try
        {
            await unitOfWork.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Someone changed the appointment after it was loaded; nothing was saved, published or scheduled. Report the
            // version the client read, which is no longer current.
            db.ChangeTracker.Clear();
            return new AppointmentCommandResult.Stale(current);
        }

        metrics.Transitioned(action);
        foreach (var missed in domainEvents.OfType<AppointmentMissed>())
        {
            metrics.Missed(missed.Reason);
        }

        return new AppointmentCommandResult.Changed(AppointmentResponse.From(appointment, db.VersionOf(appointment), now));
    }
}

/// <summary>What <see cref="AppointmentCommandRunner"/> did. Each endpoint maps a case to one response.</summary>
internal abstract record AppointmentCommandResult
{
    private AppointmentCommandResult()
    {
    }

    /// <summary>The command succeeded; the appointment's new representation, whose <c>etag</c> is its new version.</summary>
    /// <param name="Appointment">The appointment after the command.</param>
    public sealed record Changed(AppointmentResponse Appointment) : AppointmentCommandResult;

    /// <summary>The appointment does not exist: <c>404</c>.</summary>
    public sealed record NotFound : AppointmentCommandResult;

    /// <summary>The request has no <c>If-Match</c>: <c>428</c>.</summary>
    public sealed record PreconditionRequired : AppointmentCommandResult;

    /// <summary>The entity tag is not the appointment's current version: <c>412</c>.</summary>
    /// <param name="CurrentEntityTag">The version the appointment had when it was loaded.</param>
    public sealed record Stale(string CurrentEntityTag) : AppointmentCommandResult;

    /// <summary>The domain refused the command: <c>409</c> (<see cref="DomainProblems"/>).</summary>
    /// <param name="Error">Why.</param>
    /// <param name="CurrentEntityTag">The appointment's version, unchanged.</param>
    public sealed record Refused(DomainError Error, string CurrentEntityTag) : AppointmentCommandResult;
}
