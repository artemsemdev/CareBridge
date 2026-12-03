using CareBridge.BuildingBlocks.Contracts;

namespace Monitoring.Contracts;

/// <summary>
/// Published when a Critical alert is escalated because nobody acknowledged it within the SLA
/// (<c>Monitoring:Alerts:CriticalAcknowledgementSla</c>). The alert stays open; notifications page the clinician on call.
/// </summary>
/// <param name="AlertId">The alert.</param>
/// <param name="CaseId">The case it is about.</param>
/// <param name="AlertType">What raised it.</param>
/// <param name="Severity">How urgent it is: Critical.</param>
/// <param name="RaisedAt">When it was raised, in UTC.</param>
/// <param name="EscalatedAt">When it was escalated, in UTC.</param>
/// <param name="RuleCode">The rule id of a threshold or trend alert; <see langword="null"/> for a missed milestone.</param>
/// <param name="MilestoneId">The missed care-plan milestone of a missed-milestone alert.</param>
[IntegrationEvent("carebridge.monitoring.alert-escalated", version: 1)]
public sealed record AlertEscalated(
    Guid AlertId,
    Guid CaseId,
    AlertType AlertType,
    AlertSeverity Severity,
    DateTimeOffset RaisedAt,
    DateTimeOffset EscalatedAt,
    string? RuleCode = null,
    Guid? MilestoneId = null) : IIntegrationEvent;
