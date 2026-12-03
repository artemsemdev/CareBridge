namespace Monitoring.Api.Features.EscalateAlerts;

/// <summary>
/// The command that escalates a Critical alert if nobody acknowledged it within the SLA. It never leaves the process: it is
/// scheduled on the durable local queue <see cref="AlertEscalationQueue.Name"/> for the alert's raised time plus the SLA,
/// in the same transaction as the alert (<see cref="Shared.AlertOutbox"/>), and <see cref="EscalateAlertHandler"/> handles
/// it then.
/// </summary>
/// <remarks>
/// It carries the alert id only, so the message stored in the inbox table is PHI-free. Public, because Wolverine compiles
/// the code that calls its handler into another assembly.
/// </remarks>
/// <param name="AlertId">The alert.</param>
public sealed record EscalateAlert(Guid AlertId);
