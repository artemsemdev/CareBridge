using Insights.Domain.Projections;

namespace Insights.Domain.Queries;

/// <summary>
/// The "30-day readmission risk proxy" of the operations dashboard (#87): a synthetic, explainable indicator computed
/// from the events insights already has. It is not a clinical risk model and says so wherever it is shown.
/// </summary>
/// <remarks>
/// <list type="bullet">
///   <item><b>In window:</b> an active case (open, active or on hold) discharged within the last
///   <see cref="WindowDays"/> days: the period a 30-day readmission would fall in.</item>
///   <item><b>At risk:</b> a case in the window with at least one warning sign: an unresolved High or Critical alert, a
///   milestone that is currently missed, or an appointment reported missed within the window.</item>
///   <item><b>Readmitted:</b> a case that became Readmitted within <see cref="WindowDays"/> days of its discharge, counted
///   while the readmission itself is within the last <see cref="WindowDays"/> days: the observed outcome the proxy is
///   meant to anticipate.</item>
/// </list>
/// All three are evaluated at query time against the caller's clock, like every other time-dependent value.
/// </remarks>
public static class ReadmissionRiskProxy
{
    /// <summary>The window: 30 days after discharge.</summary>
    public const int WindowDays = 30;

    /// <summary>Returns the first discharge date inside the window at <paramref name="asOf"/>.</summary>
    /// <param name="asOf">The instant to judge at.</param>
    /// <returns>The earliest discharge date a case in the window can have.</returns>
    public static DateOnly WindowStart(DateTimeOffset asOf) => DateOnly.FromDateTime(asOf.UtcDateTime).AddDays(-WindowDays);

    /// <summary>Returns whether a case is in the window.</summary>
    /// <param name="state">The case.</param>
    /// <param name="asOf">The instant to judge at.</param>
    /// <returns><see langword="true"/> for an active case discharged within the window.</returns>
    public static bool IsInWindow(CaseState state, DateTimeOffset asOf)
    {
        ArgumentNullException.ThrowIfNull(state);
        return state.IsActive && state.DischargedOn >= WindowStart(asOf);
    }

    /// <summary>Returns whether a case was readmitted within the window of its discharge, recently.</summary>
    /// <param name="state">The case.</param>
    /// <param name="asOf">The instant to judge at.</param>
    /// <returns><see langword="true"/> for a 30-day readmission within the last 30 days.</returns>
    public static bool IsRecentReadmission(CaseState state, DateTimeOffset asOf)
    {
        ArgumentNullException.ThrowIfNull(state);
        return state is { ReadmittedAt: { } readmittedAt, DischargedOn: { } dischargedOn }
            && readmittedAt <= asOf
            && readmittedAt > asOf.AddDays(-WindowDays)
            && DateOnly.FromDateTime(readmittedAt.UtcDateTime) <= dischargedOn.AddDays(WindowDays);
    }

    /// <summary>Returns whether a missed appointment counts as a warning sign at <paramref name="asOf"/>.</summary>
    /// <param name="state">The appointment.</param>
    /// <param name="asOf">The instant to judge at.</param>
    /// <returns><see langword="true"/> when it was reported missed within the window.</returns>
    public static bool IsRecentMiss(AppointmentState state, DateTimeOffset asOf)
    {
        ArgumentNullException.ThrowIfNull(state);
        return state.MissedAt is { } missedAt && missedAt <= asOf && missedAt > asOf.AddDays(-WindowDays);
    }
}
