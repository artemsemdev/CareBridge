namespace Monitoring.Contracts;

/// <summary>
/// What raised an alert, on the wire, written as its member name: the contract copy of the domain's alert type. Adding,
/// removing or renaming a value is a breaking change of every event that uses it (a new event version).
/// </summary>
public enum AlertType
{
    /// <summary>A threshold rule graded one reading as abnormal; <c>ruleCode</c> starts with <c>threshold.</c>.</summary>
    Threshold,

    /// <summary>A trend rule found a change over a case's readings; <c>ruleCode</c> starts with <c>trend.</c>.</summary>
    Trend,

    /// <summary>A care-plan milestone was missed; <c>milestoneId</c> names it and there is no <c>ruleCode</c>.</summary>
    MissedMilestone,
}
