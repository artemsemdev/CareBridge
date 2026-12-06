using Insights.Domain.Events;

namespace Insights.Domain.Projections;

/// <summary>
/// One row of <c>alert_stats_daily</c>: how many alerts of one severity were raised, acknowledged, escalated and resolved
/// on one UTC day. Each alert event counts once, on the day of its own timestamp, so the counts are sums of independent
/// facts: they do not depend on the order the events arrive in, and the event archive makes sure each event is counted
/// once. An alert counts as raised on the day of the reading that raised it (<see cref="RaisedDayOf"/>), not the day
/// monitoring processed it.
/// </summary>
/// <param name="Day">The UTC day.</param>
/// <param name="Severity">The severity.</param>
/// <param name="Raised">Alerts raised that day.</param>
/// <param name="Acknowledged">Alerts acknowledged that day.</param>
/// <param name="Escalated">Alerts escalated that day.</param>
/// <param name="Resolved">Alerts resolved that day.</param>
public sealed record AlertDayStats(DateOnly Day, AlertSeverity Severity, int Raised, int Acknowledged, int Escalated, int Resolved)
{
    /// <summary>Returns the UTC day of an instant.</summary>
    /// <param name="instant">The instant.</param>
    /// <returns>Its day in UTC.</returns>
    public static DateOnly DayOf(DateTimeOffset instant) => DateOnly.FromDateTime(instant.UtcDateTime);

    /// <summary>
    /// Returns the UTC day a raised alert counts on: the day its reading was taken (<see cref="AlertRaised.EffectiveAt"/>),
    /// so readings that arrive late, such as the demo's 30 days of back-dated history (#306), land on their own days. The
    /// earlier of that and <see cref="AlertRaised.RaisedAt"/>, because a device clock may run a few minutes fast; the raise
    /// time alone when there is no reading (a missed milestone, or an event from before the field existed).
    /// </summary>
    /// <param name="raised">The event.</param>
    /// <returns>The day in UTC.</returns>
    public static DateOnly RaisedDayOf(AlertRaised raised)
    {
        ArgumentNullException.ThrowIfNull(raised);

        return DayOf(raised.EffectiveAt is { } effectiveAt && effectiveAt < raised.RaisedAt ? effectiveAt : raised.RaisedAt);
    }

    /// <summary>Adds the counts of two rows of the same day and severity.</summary>
    /// <param name="left">One row.</param>
    /// <param name="right">The other.</param>
    /// <returns>The sum.</returns>
    public static AlertDayStats Merge(AlertDayStats left, AlertDayStats right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);

        return left with
        {
            Raised = left.Raised + right.Raised,
            Acknowledged = left.Acknowledged + right.Acknowledged,
            Escalated = left.Escalated + right.Escalated,
            Resolved = left.Resolved + right.Resolved,
        };
    }
}
