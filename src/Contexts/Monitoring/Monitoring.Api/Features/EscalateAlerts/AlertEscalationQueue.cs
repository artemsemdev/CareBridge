using Wolverine;

namespace Monitoring.Api.Features.EscalateAlerts;

/// <summary>
/// The durable local queue that runs scheduled escalations (<see cref="EscalateAlert"/>). A Critical alert's escalation is
/// staged with the alert, scheduled for its raised time plus <c>Monitoring:Alerts:CriticalAcknowledgementSla</c>, in the
/// same transaction: the envelope waits in <c>wolverine.wolverine_incoming_envelopes</c> with the status <c>Scheduled</c>,
/// so it survives a restart, and the durability agent of any replica runs it when it is due. No broker is involved.
/// </summary>
internal static class AlertEscalationQueue
{
    /// <summary>The name of the durable local queue.</summary>
    public const string Name = "alert-escalation";

    /// <summary>Routes <see cref="EscalateAlert"/> to the durable local queue.</summary>
    /// <param name="wolverine">The Wolverine options.</param>
    public static void Configure(WolverineOptions wolverine)
    {
        ArgumentNullException.ThrowIfNull(wolverine);

        wolverine.PublishMessage<EscalateAlert>().ToLocalQueue(Name);
        wolverine.LocalQueue(Name).UseDurableInbox();
    }
}
