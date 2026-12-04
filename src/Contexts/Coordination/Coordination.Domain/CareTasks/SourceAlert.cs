namespace Coordination.Domain.CareTasks;

/// <summary>What raised a monitoring alert, as coordination sees it: the copy of monitoring's <c>alertType</c>.</summary>
public enum AlertKind
{
    /// <summary>A threshold rule graded one reading as abnormal.</summary>
    Threshold,

    /// <summary>A trend rule found a change over a case's readings.</summary>
    Trend,

    /// <summary>A care-plan milestone was missed; the alert carries the milestone id.</summary>
    MissedMilestone,
}

/// <summary>How urgent a monitoring alert is, as coordination sees it, from the least to the most urgent.</summary>
public enum AlertSeverity
{
    /// <summary>Worth a look at the next routine review.</summary>
    Low,

    /// <summary>Review today.</summary>
    Medium,

    /// <summary>Act today.</summary>
    High,

    /// <summary>Act now.</summary>
    Critical,
}

/// <summary>
/// The monitoring alert a task is created for: what monitoring's <c>alert-raised</c> carries, in the domain's terms. The
/// API maps the integration event to it, so the domain never references another context. It holds identifiers, codes and
/// instants only: the alert's title, description and reading stay in monitoring.
/// </summary>
/// <param name="AlertId">The alert.</param>
/// <param name="CaseId">The case it is about.</param>
/// <param name="Kind">What raised it.</param>
/// <param name="Severity">How urgent it is.</param>
/// <param name="RaisedAt">When monitoring raised it: the start of the task's SLA.</param>
/// <param name="RuleCode">The rule of a threshold or trend alert, for example <c>threshold.heart-rate</c>.</param>
/// <param name="MilestoneId">The missed care-plan milestone of a missed-milestone alert.</param>
public sealed record SourceAlert(
    Guid AlertId,
    Guid CaseId,
    AlertKind Kind,
    AlertSeverity Severity,
    DateTimeOffset RaisedAt,
    string? RuleCode = null,
    Guid? MilestoneId = null);
