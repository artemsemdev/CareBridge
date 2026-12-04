using Coordination.Domain.Appointments;

namespace Coordination.Api.Features.AppointmentSettings;

/// <summary>
/// The appointment settings, bound from <c>Coordination:Appointments</c> and checked at start-up. The default is in
/// <c>appsettings.json</c> as well, so the configuration shows it.
/// </summary>
/// <remarks>
/// <para>
/// <b>Grace period.</b> A booked appointment that nobody completed, canceled or marked a no-show by its start plus
/// <see cref="MissedGracePeriod"/> is reported missed (<c>appointment-missed</c>, reason <c>not-completed</c>) by the
/// scheduled missed-appointment check. 4 hours by default: a visit takes time and the clinic reports back later, but the
/// report stays on the same working day. Booking fixes the instant, so a changed setting applies to later bookings only.
/// </para>
/// <para>Public, like every type in a Wolverine handler's signature: Wolverine compiles that code into another assembly.</para>
/// </remarks>
public sealed class AppointmentOptions
{
    /// <summary>The configuration section.</summary>
    public const string SectionName = "Coordination:Appointments";

    /// <summary>The start-up error when a setting is out of range.</summary>
    public const string ValidationMessage =
        "Coordination:Appointments is invalid: MissedGracePeriod must be positive and at most 7.00:00:00.";

    /// <summary>Gets or sets how long after its start a booked appointment may stay without a completion.</summary>
    public TimeSpan MissedGracePeriod { get; set; } = MissedAppointmentPolicy.Default.GracePeriod;

    /// <summary>Gets the grace period as the domain's policy.</summary>
    public MissedAppointmentPolicy Policy => new(MissedGracePeriod);

    /// <summary>Checks the settings.</summary>
    /// <returns><see langword="true"/> when every setting is in range.</returns>
    public bool IsValid() => Policy.IsValid;
}
