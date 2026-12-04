using Insights.Domain.Events;

namespace Insights.Domain.Projections;

/// <summary>
/// What insights knows about one alert (table <c>alert_state</c>). Every alert event carries the alert's case, type,
/// severity and raise time, so an acknowledgement that arrives before its <c>alert-raised</c> still gives a complete row;
/// each lifecycle step is the instant it first happened, and the status follows from them.
/// </summary>
/// <param name="AlertId">The alert.</param>
/// <param name="CaseId">Its case.</param>
/// <param name="AlertType">What raised it.</param>
/// <param name="Severity">Its severity.</param>
/// <param name="RaisedAt">When it was raised.</param>
/// <param name="RuleCode">The rule that raised it; absent for a missed milestone.</param>
/// <param name="MilestoneId">The missed milestone it is about, if any.</param>
/// <param name="AcknowledgedAt">When it was acknowledged.</param>
/// <param name="EscalatedAt">When it was escalated.</param>
/// <param name="ResolvedAt">When it was resolved.</param>
public sealed record AlertState(
    Guid AlertId,
    Guid CaseId,
    AlertType AlertType,
    AlertSeverity Severity,
    DateTimeOffset RaisedAt,
    string? RuleCode,
    Guid? MilestoneId,
    DateTimeOffset? AcknowledgedAt,
    DateTimeOffset? EscalatedAt,
    DateTimeOffset? ResolvedAt)
{
    /// <summary>The severities the readmission risk proxy counts (<see cref="ReadmissionRiskProxy"/>).</summary>
    public static IReadOnlyList<AlertSeverity> UrgentSeverities { get; } = [AlertSeverity.High, AlertSeverity.Critical];

    /// <summary>Gets a value indicating whether the alert is not resolved yet.</summary>
    public bool IsOpen => ResolvedAt is null;

    /// <summary>Merges two partial states of the same alert (a join: commutative, associative and idempotent).</summary>
    /// <param name="left">One state.</param>
    /// <param name="right">The other.</param>
    /// <returns>The merged state.</returns>
    public static AlertState Merge(AlertState left, AlertState right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);

        // The case, type, severity and raise time are the alert's own and the same in all its events; Known keeps the
        // merge deterministic even if a producer ever disagreed with itself.
        return new AlertState(
            left.AlertId,
            Join.Known<Guid>(left.CaseId, right.CaseId) ?? left.CaseId,
            Join.KnownMember<AlertType>(left.AlertType, right.AlertType) ?? left.AlertType,
            Join.KnownMember<AlertSeverity>(left.Severity, right.Severity) ?? left.Severity,
            Join.Earliest(left.RaisedAt, right.RaisedAt) ?? left.RaisedAt,
            Join.Known(left.RuleCode, right.RuleCode),
            Join.Known(left.MilestoneId, right.MilestoneId),
            Join.Earliest(left.AcknowledgedAt, right.AcknowledgedAt),
            Join.Earliest(left.EscalatedAt, right.EscalatedAt),
            Join.Earliest(left.ResolvedAt, right.ResolvedAt));
    }
}
