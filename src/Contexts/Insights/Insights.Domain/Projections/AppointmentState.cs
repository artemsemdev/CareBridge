using Insights.Domain.Events;

namespace Insights.Domain.Projections;

/// <summary>
/// What insights knows about one appointment (table <c>appointment_state</c>): its type, when it is scheduled, its latest
/// status and when it was reported missed. The dashboard counts the upcoming ones and the risk proxy the missed ones.
/// </summary>
/// <param name="AppointmentId">The appointment.</param>
/// <param name="CaseId">Its case.</param>
/// <param name="AppointmentType">Its type.</param>
/// <param name="ScheduledAt">When it is scheduled.</param>
/// <param name="Status">The latest status.</param>
/// <param name="StatusChangedAt">When <paramref name="Status"/> was set.</param>
/// <param name="MissedAt">When coordination reported it missed (a no-show, or not completed in time).</param>
public sealed record AppointmentState(
    Guid AppointmentId,
    Guid CaseId,
    AppointmentType? AppointmentType,
    DateTimeOffset? ScheduledAt,
    AppointmentStatus? Status,
    DateTimeOffset? StatusChangedAt,
    DateTimeOffset? MissedAt)
{
    /// <summary>Merges two partial states of the same appointment (a join: commutative, associative and idempotent).</summary>
    /// <param name="left">One state.</param>
    /// <param name="right">The other.</param>
    /// <returns>The merged state.</returns>
    public static AppointmentState Merge(AppointmentState left, AppointmentState right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);

        var status = Join.LastWriterWins((left.Status, left.StatusChangedAt), (right.Status, right.StatusChangedAt));
        return new AppointmentState(
            left.AppointmentId,
            Join.Known<Guid>(left.CaseId, right.CaseId) ?? left.CaseId,
            Join.KnownMember(left.AppointmentType, right.AppointmentType),
            Join.Known(left.ScheduledAt, right.ScheduledAt),
            status.Value,
            status.At,
            Join.Earliest(left.MissedAt, right.MissedAt));
    }
}
