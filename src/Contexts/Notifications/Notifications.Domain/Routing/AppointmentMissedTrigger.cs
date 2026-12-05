namespace Notifications.Domain.Routing;

/// <summary>What kind of appointment it is: coordination's appointment type.</summary>
public enum AppointmentType
{
    /// <summary>A follow-up visit with the care team.</summary>
    FollowUp,

    /// <summary>A lab work appointment.</summary>
    LabWork,

    /// <summary>A specialist consultation.</summary>
    Specialist,
}

/// <summary>
/// An appointment coordination found missed (<c>appointment-missed</c>): a coordinator marked it a no-show, or it was
/// still booked, with no completion recorded, its grace period after the start. Coordination publishes it at most once
/// per appointment.
/// </summary>
/// <param name="AppointmentId">The appointment.</param>
/// <param name="CaseId">The case the appointment belongs to.</param>
/// <param name="AppointmentType">What kind of appointment it is.</param>
/// <param name="ScheduledAt">When it was to start.</param>
/// <param name="ReasonCode">Why it is missed: a code of <see cref="MissedAppointmentReasons"/>, or a newer one.</param>
/// <param name="MissedAt">When it was found missed.</param>
public sealed record AppointmentMissedTrigger(
    Guid AppointmentId,
    Guid CaseId,
    AppointmentType AppointmentType,
    DateTimeOffset ScheduledAt,
    string ReasonCode,
    DateTimeOffset MissedAt) : NotificationTrigger(NotificationKind.AppointmentMissed, AppointmentId, CaseId, MissedAt)
{
    /// <summary>Gets the appointment: the trigger's <see cref="NotificationTrigger.SourceId"/>.</summary>
    public Guid AppointmentId { get => SourceId; init => SourceId = value; }

    /// <summary>Gets when it was found missed: the trigger's <see cref="NotificationTrigger.OccurredAt"/>.</summary>
    public DateTimeOffset MissedAt { get => OccurredAt; init => OccurredAt = value; }
}

/// <summary>
/// The reasons coordination gives for a missed appointment. A code set, not an enum: coordination may add a reason
/// without a new event version, so a notification accepts any well-formed code and says the ones it knows in words.
/// </summary>
public static class MissedAppointmentReasons
{
    /// <summary>A coordinator marked the appointment a no-show.</summary>
    public const string NoShow = "no-show";

    /// <summary>The appointment was still booked, with no completion recorded, its grace period after the start.</summary>
    public const string NotCompleted = "not-completed";

    /// <summary>The longest reason code.</summary>
    public const int MaxCodeLength = 32;

    /// <summary>
    /// Returns whether a reason code is well formed: 1 to <see cref="MaxCodeLength"/> lowercase ASCII letters, digits and
    /// single hyphens, starting with a letter, like <c>no-show</c>.
    /// </summary>
    /// <param name="code">The code.</param>
    /// <returns><see langword="true"/> when it is well formed.</returns>
    public static bool IsWellFormed(string? code)
    {
        if (string.IsNullOrEmpty(code) || code.Length > MaxCodeLength || !char.IsAsciiLetterLower(code[0]) || code[^1] == '-')
        {
            return false;
        }

        for (var index = 1; index < code.Length; index++)
        {
            var character = code[index];
            var allowed = char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character) || (character == '-' && code[index - 1] != '-');
            if (!allowed)
            {
                return false;
            }
        }

        return true;
    }
}
