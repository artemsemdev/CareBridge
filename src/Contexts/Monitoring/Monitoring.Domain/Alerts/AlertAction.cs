namespace Monitoring.Domain.Alerts;

/// <summary>The commands that change an <see cref="Alert"/>, one per lifecycle method.</summary>
public enum AlertAction
{
    /// <summary><see cref="Alert.Acknowledge"/>: Open to Acknowledged.</summary>
    Acknowledge,

    /// <summary><see cref="Alert.Resolve"/>: Open or Acknowledged to Resolved, with a note.</summary>
    Resolve,

    /// <summary><see cref="Alert.Escalate"/>: records the escalation of an Open Critical alert; the status stays Open.</summary>
    Escalate,
}
