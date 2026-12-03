using Monitoring.Domain.Common;

namespace Monitoring.Domain.Alerts;

/// <summary>The alert was Open, Critical and past its SLA, and is now escalated.</summary>
/// <param name="EscalatedAt">When it was escalated.</param>
public sealed record EscalationRecorded(DateTimeOffset EscalatedAt);

/// <summary>
/// The SLA has not passed yet, so nothing changed. The scheduler fired early (a replica's clock ahead of another's) and
/// should try again at <paramref name="DueAt"/>.
/// </summary>
/// <param name="DueAt">When the alert becomes due for escalation: raised at plus the SLA.</param>
public sealed record EscalationNotDue(DateTimeOffset DueAt);

/// <summary>The alert was escalated before, so nothing changed and no event was raised: a redelivered escalation lands here.</summary>
/// <param name="EscalatedAt">When it was escalated the first time.</param>
public sealed record AlreadyEscalated(DateTimeOffset EscalatedAt);

/// <summary>
/// The outcome of <see cref="Alert.Escalate"/>: escalated, not due yet, already escalated, or refused
/// (<see cref="DomainError.InvalidTransition"/> once the alert is acknowledged or resolved,
/// <see cref="DomainError.RuleViolated"/> for an alert that is not Critical). A C# 15 union, so a <c>switch</c> over the
/// four cases is exhaustive.
/// </summary>
public union EscalateResult(EscalationRecorded, EscalationNotDue, AlreadyEscalated, DomainError);
