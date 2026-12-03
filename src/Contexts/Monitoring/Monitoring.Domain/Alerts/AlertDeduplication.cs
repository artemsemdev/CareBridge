using Monitoring.Domain.Rules;

namespace Monitoring.Domain.Alerts;

/// <summary>
/// Decides what a rule hit does to a case's alerts (context README, "De-duplication"): it raises a new alert, counts as a
/// repeat of the alert that already covers its case and rule, or is a duplicate that changes nothing.
/// </summary>
/// <remarks>
/// <para>For a hit of rule R for case C, in this order:</para>
/// <list type="number">
///   <item><b>Duplicate</b> when an alert of R for C already holds the hit's observation: the evaluation was retried, or
///   a late reading made the trend rule report the same anchor again with a larger rise. Nothing changes.</item>
///   <item><b>New alert</b> when C has no current alert of R: none was raised, or the last one was resolved.</item>
///   <item><b>New alert</b> when the hit is more severe than the current alert: a critical reading must not disappear
///   into an acknowledged high alert. The current alert stops absorbing repeats.</item>
///   <item><b>New alert</b> when the hit was evaluated more than the window after the current alert was raised: an
///   unresolved alert silences its rule for at most the window, so a problem that persists for days is raised again.
///   The current alert stops absorbing repeats.</item>
///   <item>Otherwise a <b>repeat</b> of the current alert: its observation and repeat count grow, nothing else changes.</item>
/// </list>
/// <para>
/// The window counts from <see cref="Alert.RaisedAt"/>, not from the last repeat, so a stream of readings cannot keep one
/// alert open forever.
/// </para>
/// </remarks>
public static class AlertDeduplication
{
    /// <summary>Decides what a hit does.</summary>
    /// <param name="hit">The hit.</param>
    /// <param name="current">
    /// The case's current alert of the hit's rule (the one whose <see cref="Alert.DeduplicationKey"/> is the rule id), if
    /// any.
    /// </param>
    /// <param name="alreadyAlerted">
    /// Whether any alert of the hit's rule for its case, current or not, already holds the hit's observation.
    /// </param>
    /// <param name="window">The de-duplication window.</param>
    /// <returns>The decision.</returns>
    /// <exception cref="ArgumentException">The current alert is of another case or rule.</exception>
    public static DeduplicationDecision Decide(RuleHit hit, Alert? current, bool alreadyAlerted, TimeSpan window)
    {
        ArgumentNullException.ThrowIfNull(hit);

        if (current is not null && (current.CaseId != hit.CaseId || !string.Equals(current.RuleId, hit.Rule.Id, StringComparison.Ordinal)))
        {
            throw new ArgumentException("The current alert must be of the hit's case and rule.", nameof(current));
        }

        if (alreadyAlerted || current?.HasSeen(hit.ObservationId) == true)
        {
            return new DuplicateHit();
        }

        if (current is null || current.IsResolved)
        {
            return new RaiseNewAlert(Supersedes: null, RaiseReason.NoCurrentAlert);
        }

        if (hit.Severity > current.Severity)
        {
            return new RaiseNewAlert(current, RaiseReason.MoreSevere);
        }

        if (hit.EvaluatedAt - current.RaisedAt > window)
        {
            return new RaiseNewAlert(current, RaiseReason.WindowElapsed);
        }

        return new RepeatOfAlert(current);
    }
}

/// <summary>Why a hit raises a new alert.</summary>
public enum RaiseReason
{
    /// <summary>The case has no current alert of the rule.</summary>
    NoCurrentAlert,

    /// <summary>The hit is more severe than the current alert.</summary>
    MoreSevere,

    /// <summary>The current alert was raised more than the window before the hit.</summary>
    WindowElapsed,
}

/// <summary>The hit raises a new alert.</summary>
/// <param name="Supersedes">The current alert, which stops absorbing repeats (<see cref="Alert.StopDeduplicating"/>), if any.</param>
/// <param name="Reason">Why.</param>
public sealed record RaiseNewAlert(Alert? Supersedes, RaiseReason Reason);

/// <summary>The hit is a repeat of the current alert (<see cref="Alert.RecordRepeat"/>).</summary>
/// <param name="Alert">The current alert.</param>
public sealed record RepeatOfAlert(Alert Alert);

/// <summary>An alert already holds the hit's observation: nothing changes.</summary>
public sealed record DuplicateHit;

/// <summary>The outcome of <see cref="AlertDeduplication.Decide"/>. A C# 15 union, so a <c>switch</c> over the three cases is exhaustive.</summary>
public union DeduplicationDecision(RaiseNewAlert, RepeatOfAlert, DuplicateHit);
