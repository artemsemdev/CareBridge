using CareBridge.BuildingBlocks.Contracts;

namespace Monitoring.Contracts;

/// <summary>
/// Published when someone resolves an alert (Open or Acknowledged to Resolved). The resolution note stays in monitoring.
/// </summary>
/// <param name="AlertId">The alert.</param>
/// <param name="CaseId">The case it is about.</param>
/// <param name="AlertType">What raised it.</param>
/// <param name="Severity">How urgent it is.</param>
/// <param name="RaisedAt">When it was raised, in UTC.</param>
/// <param name="ResolvedAt">When it was resolved, in UTC.</param>
/// <param name="RuleCode">The rule id of a threshold or trend alert; <see langword="null"/> for a missed milestone.</param>
/// <param name="MilestoneId">The missed care-plan milestone of a missed-milestone alert.</param>
/// <param name="AcknowledgedAt">When it was acknowledged; <see langword="null"/> when it was resolved without (dismissed).</param>
/// <param name="EscalatedAt">When it was escalated, if it was.</param>
[IntegrationEvent("carebridge.monitoring.alert-resolved", version: 1)]
public sealed record AlertResolved(
    Guid AlertId,
    Guid CaseId,
    AlertType AlertType,
    AlertSeverity Severity,
    DateTimeOffset RaisedAt,
    DateTimeOffset ResolvedAt,
    string? RuleCode = null,
    Guid? MilestoneId = null,
    DateTimeOffset? AcknowledgedAt = null,
    DateTimeOffset? EscalatedAt = null) : IIntegrationEvent;
