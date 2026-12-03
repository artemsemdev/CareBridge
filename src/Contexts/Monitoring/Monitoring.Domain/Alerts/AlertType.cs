namespace Monitoring.Domain.Alerts;

/// <summary>What raised an <see cref="Alert"/>.</summary>
public enum AlertType
{
    /// <summary>A threshold rule graded one reading as abnormal (<see cref="Rules.ThresholdRule"/>).</summary>
    Threshold,

    /// <summary>A trend rule found a change over a window of a case's readings (<see cref="Rules.TrendRule"/>).</summary>
    Trend,

    /// <summary>A care-plan milestone passed its due date while still open (care-management's <c>milestone-missed</c>, #71).</summary>
    MissedMilestone,
}
