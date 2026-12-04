using System.ComponentModel;
using CareBridge.BuildingBlocks.Api.Concurrency;
using Coordination.Domain.Appointments;

namespace Coordination.Api.Features.Shared;

/// <summary>
/// An appointment as the API returns it: from the list, <c>GET /api/v1/appointments/{id}</c>, creation and the lifecycle
/// commands. The <c>etag</c> is the appointment's version, the same value as the <c>ETag</c> header of <c>GET</c>, so a
/// client can act on an appointment straight from the list.
/// </summary>
/// <param name="Id">The appointment id.</param>
/// <param name="CaseId">The case it belongs to.</param>
/// <param name="Type">What kind of appointment it is.</param>
/// <param name="Status">Where it stands.</param>
/// <param name="ScheduledAt">When it starts.</param>
/// <param name="DurationMinutes">How long it takes.</param>
/// <param name="Location">Where it takes place.</param>
/// <param name="MilestoneId">The milestone it fulfils.</param>
/// <param name="Overdue">Whether it is overdue.</param>
/// <param name="MissedAfter">When it counts as missed.</param>
/// <param name="MissedAt">When it was found missed.</param>
/// <param name="MissedReason">Why it counts as missed.</param>
/// <param name="ProposedAt">When it was proposed.</param>
/// <param name="BookedAt">When it was booked.</param>
/// <param name="BookedBy">Who booked it.</param>
/// <param name="CompletedAt">When it was completed.</param>
/// <param name="CompletedBy">Who completed it.</param>
/// <param name="CanceledAt">When it was canceled.</param>
/// <param name="CanceledBy">Who canceled it.</param>
/// <param name="NoShowAt">When it was marked a no-show.</param>
/// <param name="NoShowBy">Who marked it.</param>
/// <param name="Etag">The appointment's version.</param>
internal sealed record AppointmentResponse(
    Guid Id,
    Guid CaseId,
    [property: Description("What kind of appointment it is: followUp, labWork or specialist.")]
    AppointmentType Type,
    [property: Description("Where the appointment stands: proposed, booked, completed, canceled or noShow.")]
    AppointmentStatus Status,
    [property: Description("When the appointment starts, in UTC.")]
    DateTimeOffset ScheduledAt,
    [property: Description("How long it takes, in minutes.")]
    int DurationMinutes,
    [property: Description("Where it takes place, for example a clinic and room; may be empty. Never published in an event.")]
    string Location,
    [property: Description("The care-plan milestone the appointment fulfils. Completing the appointment reports it to care management.")]
    Guid? MilestoneId,
    [property: Description("Whether the appointment is overdue now: booked, and past missedAfter without a completion.")]
    bool Overdue,
    [property: Description("When a booked appointment counts as missed if nobody completed it: its start plus the grace period, in UTC. Null until it is booked.")]
    DateTimeOffset? MissedAfter,
    [property: Description("When it was found missed, in UTC: marked a no-show, or reported by the missed-appointment check.")]
    DateTimeOffset? MissedAt,
    [property: Description("Why it counts as missed: noShow (a coordinator marked it) or notCompleted (still booked after missedAfter).")]
    MissedReason? MissedReason,
    [property: Description("When the appointment was proposed, in UTC.")]
    DateTimeOffset ProposedAt,
    [property: Description("When it was booked, in UTC.")]
    DateTimeOffset? BookedAt,
    [property: Description("The subject of the user who booked it.")]
    string? BookedBy,
    [property: Description("When it was completed, in UTC.")]
    DateTimeOffset? CompletedAt,
    [property: Description("The subject of the user who completed it.")]
    string? CompletedBy,
    [property: Description("When it was canceled, in UTC.")]
    DateTimeOffset? CanceledAt,
    [property: Description("The subject of the user who canceled it.")]
    string? CanceledBy,
    [property: Description("When it was marked a no-show, in UTC.")]
    DateTimeOffset? NoShowAt,
    [property: Description("The subject of the user who marked it a no-show.")]
    string? NoShowBy,
    [property: Description("The appointment's version, the same value as the ETag header: send it in If-Match to change the appointment.")]
    string Etag)
{
    /// <summary>Maps an appointment and its version.</summary>
    /// <param name="appointment">The appointment.</param>
    /// <param name="version">The version of its row (<c>xmin</c>).</param>
    /// <param name="now">The current time, for <see cref="Overdue"/>.</param>
    /// <returns>The representation.</returns>
    public static AppointmentResponse From(Appointment appointment, uint version, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(appointment);

        return new AppointmentResponse(
            appointment.Id,
            appointment.CaseId,
            appointment.Type,
            appointment.Status,
            appointment.ScheduledAt,
            appointment.DurationMinutes,
            appointment.Location,
            appointment.MilestoneId,
            appointment.IsOverdue(now),
            appointment.MissedAfter,
            appointment.MissedAt,
            appointment.MissedReason,
            appointment.ProposedAt,
            appointment.BookedAt,
            appointment.BookedBy,
            appointment.CompletedAt,
            appointment.CompletedBy,
            appointment.CanceledAt,
            appointment.CanceledBy,
            appointment.NoShowAt,
            appointment.NoShowBy,
            EntityTags.FromVersion(version));
    }
}
