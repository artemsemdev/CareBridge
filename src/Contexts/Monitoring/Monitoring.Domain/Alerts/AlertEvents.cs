using Monitoring.Domain.Common;

namespace Monitoring.Domain.Alerts;

/// <summary>An alert was raised: from a rule hit, or for a missed milestone.</summary>
/// <param name="AlertId">The alert.</param>
/// <param name="OccurredAt">When it was raised.</param>
public sealed record AlertRaised(Guid AlertId, DateTimeOffset OccurredAt) : IDomainEvent;

/// <summary>An alert was acknowledged: Open to Acknowledged.</summary>
/// <param name="AlertId">The alert.</param>
/// <param name="OccurredAt">When it was acknowledged.</param>
public sealed record AlertAcknowledged(Guid AlertId, DateTimeOffset OccurredAt) : IDomainEvent;

/// <summary>An alert was resolved: Open or Acknowledged to Resolved. The note stays on the alert.</summary>
/// <param name="AlertId">The alert.</param>
/// <param name="OccurredAt">When it was resolved.</param>
public sealed record AlertResolved(Guid AlertId, DateTimeOffset OccurredAt) : IDomainEvent;

/// <summary>An Open Critical alert was escalated because nobody acknowledged it within the SLA. The status stays Open.</summary>
/// <param name="AlertId">The alert.</param>
/// <param name="OccurredAt">When it was escalated.</param>
public sealed record AlertEscalated(Guid AlertId, DateTimeOffset OccurredAt) : IDomainEvent;
