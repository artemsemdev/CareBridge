using CareBridge.BuildingBlocks.Contracts;

namespace Monitoring.Contracts;

/// <summary>
/// Published when someone acknowledges an alert (Open to Acknowledged). Who did it stays in monitoring: the token's
/// subject is not a user id the event policy allows.
/// </summary>
/// <param name="AlertId">The alert.</param>
/// <param name="CaseId">The case it is about.</param>
/// <param name="AlertType">What raised it.</param>
/// <param name="Severity">How urgent it is.</param>
/// <param name="RaisedAt">When it was raised, in UTC.</param>
/// <param name="AcknowledgedAt">When it was acknowledged, in UTC.</param>
/// <param name="RuleCode">The rule id of a threshold or trend alert; <see langword="null"/> for a missed milestone.</param>
/// <param name="MilestoneId">The missed care-plan milestone of a missed-milestone alert.</param>
/// <param name="EscalatedAt">When the alert was escalated before it was acknowledged, if it was.</param>
[IntegrationEvent("carebridge.monitoring.alert-acknowledged", version: 1)]
public sealed record AlertAcknowledged(
    Guid AlertId,
    Guid CaseId,
    AlertType AlertType,
    AlertSeverity Severity,
    DateTimeOffset RaisedAt,
    DateTimeOffset AcknowledgedAt,
    string? RuleCode = null,
    Guid? MilestoneId = null,
    DateTimeOffset? EscalatedAt = null) : IIntegrationEvent;
