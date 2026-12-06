using CareBridge.BuildingBlocks.Contracts;

namespace Monitoring.Contracts;

/// <summary>
/// Published when monitoring raises an alert, in the same transaction as the alert (transactional outbox): a rule graded
/// a reading or a trend as abnormal, or a care-plan milestone was missed. A hit that de-duplication absorbs into an
/// existing alert publishes nothing.
/// </summary>
/// <remarks>
/// PHI minimization (docs/architecture/event-contract-policy.md, section 4): the event says that an alert of a kind and
/// severity was raised for a case, not what the reading was. The title, description and evidence stay in monitoring; a
/// screen that shows them reads the alert through the BFF. Coordination creates a task from it and notifications tell the
/// coordinator (ADR-014); a missed-milestone alert carries the milestone id, so coordination can copy it onto the task.
/// </remarks>
/// <param name="AlertId">The alert.</param>
/// <param name="CaseId">The case it is about.</param>
/// <param name="AlertType">What raised it.</param>
/// <param name="Severity">How urgent it is.</param>
/// <param name="RaisedAt">
/// When it was raised, in UTC, by monitoring's clock: the start of the acknowledgement SLA and of a task's SLA.
/// </param>
/// <param name="RuleCode">The rule id of a threshold or trend alert, for example <c>threshold.heart-rate</c>; <see langword="null"/> for a missed milestone.</param>
/// <param name="RuleVersion">The version of the rule's definition that raised it.</param>
/// <param name="ObservationId">The observation that raised a rule alert: the reading, or the trend's latest reading.</param>
/// <param name="MilestoneId">The missed care-plan milestone of a missed-milestone alert.</param>
/// <param name="EffectiveAt">
/// When the reading that raised a rule alert was taken (the <c>effectiveAt</c> of <paramref name="ObservationId"/>), in
/// UTC: the alert's event time, which is earlier than <paramref name="RaisedAt"/> when the reading arrived late.
/// Absent for a missed milestone, and from producers before #306.
/// </param>
[IntegrationEvent("carebridge.monitoring.alert-raised", version: 1)]
public sealed record AlertRaised(
    Guid AlertId,
    Guid CaseId,
    AlertType AlertType,
    AlertSeverity Severity,
    DateTimeOffset RaisedAt,
    string? RuleCode = null,
    int? RuleVersion = null,
    Guid? ObservationId = null,
    Guid? MilestoneId = null,
    DateTimeOffset? EffectiveAt = null) : IIntegrationEvent;
