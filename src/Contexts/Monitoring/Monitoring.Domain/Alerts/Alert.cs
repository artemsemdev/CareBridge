using Monitoring.Domain.Common;
using Monitoring.Domain.Rules;

namespace Monitoring.Domain.Alerts;

/// <summary>
/// Something about a case that needs a person: a reading a rule graded as abnormal (<see cref="AlertType.Threshold"/>), a
/// trend in a case's readings (<see cref="AlertType.Trend"/>) or a care-plan milestone that was missed
/// (<see cref="AlertType.MissedMilestone"/>, #71). It records what raised it, how severe it is and where triage stands.
/// </summary>
/// <remarks>
/// <para>
/// <b>Lifecycle</b> (context README, "Alerts"): Open → Acknowledged (<see cref="Acknowledge"/>), Open or Acknowledged →
/// Resolved (<see cref="Resolve"/>, with a <see cref="ResolutionNote"/>). Resolved is terminal. Resolving an Open alert
/// directly is allowed: it is how a clinician dismisses a reading that needs no follow-up (the PRD's "dismissed"), and
/// the alert then keeps no acknowledgement, so "acknowledged within the SLA" is never faked. Any other move returns
/// <see cref="DomainError.InvalidTransition"/> and changes nothing.
/// </para>
/// <para>
/// <b>Escalation</b> is a recorded fact, not a status: an Open Critical alert that nobody acknowledged within the SLA
/// gets <see cref="EscalatedAt"/> (<see cref="Escalate"/>) and stays Open, so acknowledging and resolving work the same
/// way afterwards.
/// </para>
/// <para>
/// <b>Two times.</b> <see cref="RaisedAt"/> is when monitoring raised the alert, by its own clock: the SLA, escalation,
/// the de-duplication window and the latency budgets count from it, because nobody can act on an alert before it exists.
/// <see cref="EffectiveAt"/> is when the reading that raised a rule alert was taken. The two differ when readings arrive
/// late (a device's batch, or the demo's back-dated history, #306); insights counts an alert on the day of its reading.
/// </para>
/// <para>
/// <b>Repeats.</b> A rule alert absorbs later hits of the same rule for the same case while it is the case's
/// de-duplication target for that rule (<see cref="DeduplicationKey"/>, see <see cref="AlertDeduplication"/>): each new
/// anchor observation is added to <see cref="ObservationIds"/> and counted in <see cref="RepeatCount"/>. The evidence
/// stays that of the first hit.
/// </para>
/// </remarks>
public sealed class Alert : AggregateRoot
{
    /// <summary>The longest title: a rule's band or criterion title, or a missed milestone's.</summary>
    public const int MaxTitleLength = 200;

    /// <summary>The longest description.</summary>
    public const int MaxDescriptionLength = 1000;

    private const string EntityName = nameof(Alert);

    private readonly List<Guid> _observationIds = [];

    private Alert(Guid id, Guid caseId, AlertType type, Severity severity, string title, string description, DateTimeOffset raisedAt)
        : base(id)
    {
        CaseId = caseId;
        Type = type;
        Severity = severity;
        Title = title;
        Description = description;
        Status = AlertStatus.Open;
        RaisedAt = raisedAt;
        LastOccurredAt = raisedAt;
    }

#pragma warning disable CS8618 // The object-relational mapper sets every property when it materializes an alert.
    private Alert()
    {
    }
#pragma warning restore CS8618

    /// <summary>Gets the case the alert is about.</summary>
    public Guid CaseId { get; }

    /// <summary>Gets what raised the alert.</summary>
    public AlertType Type { get; }

    /// <summary>Gets how urgent the alert is.</summary>
    public Severity Severity { get; }

    /// <summary>Gets a short title for the triage queue, for example <c>High heart rate</c>.</summary>
    public string Title { get; }

    /// <summary>Gets a sentence for the clinician; a rule alert's states the reading, so it is PHI.</summary>
    public string Description { get; }

    /// <summary>Gets the rule id of a rule alert, for example <c>threshold.heart-rate</c>; <see langword="null"/> for a missed milestone.</summary>
    public string? RuleId { get; private init; }

    /// <summary>Gets the version of the rule's definition that raised the alert.</summary>
    public int? RuleVersion { get; private init; }

    /// <summary>Gets the LOINC code of the readings a rule alert is about.</summary>
    public string? ObservationCode { get; private init; }

    /// <summary>Gets the observation that raised a rule alert: the reading of a threshold hit, the anchor of a trend hit.</summary>
    public Guid? ObservationId { get; private init; }

    /// <summary>Gets what the rule decided on when it raised the alert; <see langword="null"/> for a missed milestone.</summary>
    public AlertEvidence? Evidence { get; private init; }

    /// <summary>
    /// Gets every observation whose hit the alert holds, the raising one first, then the repeats in the order they came.
    /// A hit whose observation is in this list is a duplicate and changes nothing.
    /// </summary>
    public IReadOnlyList<Guid> ObservationIds => _observationIds;

    /// <summary>Gets the missed milestone of a <see cref="AlertType.MissedMilestone"/> alert, from care-management.</summary>
    public Guid? MilestoneId { get; private init; }

    /// <summary>
    /// Gets when the alert was raised: when the rules evaluated the hit (or the missed milestone arrived), by monitoring's
    /// clock. The acknowledgement SLA, escalation and the de-duplication window count from it.
    /// </summary>
    public DateTimeOffset RaisedAt { get; }

    /// <summary>
    /// Gets when the reading that raised a rule alert was taken: the effective time of <see cref="ObservationId"/> (the
    /// threshold hit's reading, the trend's anchor), as the <see cref="Evidence"/> records it. Usually earlier than
    /// <see cref="RaisedAt"/> by however long the reading took to arrive and be evaluated (a fast device clock can put it
    /// up to <see cref="Observations.EffectiveTime.ClockSkew"/> later). <see langword="null"/> for a missed milestone,
    /// which has no reading.
    /// </summary>
    public DateTimeOffset? EffectiveAt =>
        Evidence?.Readings.FirstOrDefault(reading => reading.ObservationId == ObservationId)?.EffectiveAt;

    /// <summary>Gets when its latest hit was evaluated: <see cref="RaisedAt"/> until a repeat.</summary>
    public DateTimeOffset LastOccurredAt { get; private set; }

    /// <summary>Gets how many later hits the alert absorbed (<see cref="ObservationIds"/> minus the raising one).</summary>
    public int RepeatCount { get; private set; }

    /// <summary>Gets where the alert stands.</summary>
    public AlertStatus Status { get; private set; }

    /// <summary>Gets when it was acknowledged; <see langword="null"/> if it never was (also when it was resolved directly).</summary>
    public DateTimeOffset? AcknowledgedAt { get; private set; }

    /// <summary>Gets the subject (<c>sub</c>) of the user who acknowledged it.</summary>
    public string? AcknowledgedBy { get; private set; }

    /// <summary>Gets when it was resolved.</summary>
    public DateTimeOffset? ResolvedAt { get; private set; }

    /// <summary>Gets the subject (<c>sub</c>) of the user who resolved it.</summary>
    public string? ResolvedBy { get; private set; }

    /// <summary>Gets what was done about it: the <see cref="Alerts.ResolutionNote"/>, once resolved. May describe the patient.</summary>
    public string? ResolutionNote { get; private set; }

    /// <summary>Gets when it was escalated, if it was: an Open Critical alert nobody acknowledged within the SLA.</summary>
    public DateTimeOffset? EscalatedAt { get; private set; }

    /// <summary>
    /// Gets the key that makes this alert the target of later hits of its rule for its case: the rule id while the alert
    /// absorbs repeats, <see langword="null"/> once it is resolved or a newer alert took over
    /// (<see cref="StopDeduplicating"/>). At most one alert per case holds a key; the database enforces it with a unique
    /// index, so two concurrent evaluations cannot both raise one. A missed-milestone alert has none: its milestone id is
    /// unique instead.
    /// </summary>
    public string? DeduplicationKey { get; private set; }

    /// <summary>Gets a value indicating whether the alert is Resolved and can no longer change.</summary>
    public bool IsResolved => Status == AlertStatus.Resolved;

    /// <summary>
    /// Gets the status an action leads to from a status, or <see langword="null"/> when the action is not allowed there.
    /// This is the alert state machine; <see cref="AlertAction.Escalate"/> keeps the status.
    /// </summary>
    /// <param name="from">The current status.</param>
    /// <param name="action">The action.</param>
    /// <returns>The target status, or <see langword="null"/>.</returns>
    public static AlertStatus? TargetStatus(AlertStatus from, AlertAction action) => (from, action) switch
    {
        (AlertStatus.Open, AlertAction.Acknowledge) => AlertStatus.Acknowledged,
        (AlertStatus.Open or AlertStatus.Acknowledged, AlertAction.Resolve) => AlertStatus.Resolved,
        (AlertStatus.Open, AlertAction.Escalate) => AlertStatus.Open,
        _ => null,
    };

    /// <summary>
    /// Raises an alert from a rule hit, at the hit's evaluation time (<see cref="RaisedAt"/>; the reading's own time is
    /// <see cref="EffectiveAt"/>), and records <see cref="AlertRaised"/>. The alert becomes its case's de-duplication
    /// target for the rule. Whether the hit should raise a new alert at all is <see cref="AlertDeduplication.Decide"/>'s
    /// question.
    /// </summary>
    /// <param name="hit">The hit.</param>
    /// <returns>The new alert.</returns>
    public static Alert Raise(RuleHit hit)
    {
        ArgumentNullException.ThrowIfNull(hit);

        var type = hit.Rule.Kind == RuleKind.Trend ? AlertType.Trend : AlertType.Threshold;
        var alert = new Alert(
            Guid.CreateVersion7(hit.EvaluatedAt),
            hit.CaseId,
            type,
            hit.Severity,
            Truncate(hit.Title, MaxTitleLength),
            Truncate(hit.Description, MaxDescriptionLength),
            hit.EvaluatedAt)
        {
            RuleId = hit.Rule.Id,
            RuleVersion = hit.Rule.Version,
            ObservationCode = hit.ObservationType.Code,
            ObservationId = hit.ObservationId,
            Evidence = AlertEvidence.From(hit.Evidence),
            DeduplicationKey = hit.Rule.Id,
        };
        alert._observationIds.Add(hit.ObservationId);
        alert.Raise(new AlertRaised(alert.Id, alert.RaisedAt));
        return alert;
    }

    /// <summary>
    /// Raises an alert for a care-plan milestone that was missed (#71) and records <see cref="AlertRaised"/>. The milestone
    /// id is unique among alerts, so a redelivered <c>milestone-missed</c> can never raise a second one.
    /// </summary>
    /// <param name="caseId">The case. Never <see cref="Guid.Empty"/>.</param>
    /// <param name="milestoneId">The missed milestone. Never <see cref="Guid.Empty"/>.</param>
    /// <param name="severity">How urgent the missed milestone is.</param>
    /// <param name="title">A title of 1 to <see cref="MaxTitleLength"/> characters, for example <c>Missed: follow-up call within 48 hours</c>.</param>
    /// <param name="description">A sentence of at most <see cref="MaxDescriptionLength"/> characters; may be empty.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The alert, or <see cref="DomainError.ValidationFailed"/> for an empty id, an undefined severity or a bad title or description.</returns>
    public static Result<Alert> RaiseForMissedMilestone(
        Guid caseId,
        Guid milestoneId,
        Severity severity,
        string title,
        string description,
        DateTimeOffset now)
    {
        if (caseId == Guid.Empty)
        {
            return new DomainError.ValidationFailed("caseId", "A case id is required.");
        }

        if (milestoneId == Guid.Empty)
        {
            return new DomainError.ValidationFailed("milestoneId", "A milestone id is required.");
        }

        if (!Enum.IsDefined(severity))
        {
            return new DomainError.ValidationFailed("severity", "The severity is not a known severity.");
        }

        var trimmedTitle = title?.Trim();
        if (string.IsNullOrEmpty(trimmedTitle) || trimmedTitle.Length > MaxTitleLength)
        {
            return new DomainError.ValidationFailed("title", $"A title of 1 to {MaxTitleLength} characters is required.");
        }

        var trimmedDescription = description?.Trim() ?? string.Empty;
        if (trimmedDescription.Length > MaxDescriptionLength)
        {
            return new DomainError.ValidationFailed("description", $"A description must be at most {MaxDescriptionLength} characters.");
        }

        var alert = new Alert(Guid.CreateVersion7(now), caseId, AlertType.MissedMilestone, severity, trimmedTitle, trimmedDescription, now)
        {
            MilestoneId = milestoneId,
        };
        alert.Raise(new AlertRaised(alert.Id, now));
        return alert;
    }

    /// <summary>Returns whether the alert already holds the hit of an observation (<see cref="ObservationIds"/>).</summary>
    /// <param name="observationId">The hit's observation.</param>
    /// <returns><see langword="true"/> when a hit of that observation was raised or counted here.</returns>
    public bool HasSeen(Guid observationId) => _observationIds.Contains(observationId);

    /// <summary>
    /// Counts a later hit of the same rule for the same case: adds its observation to <see cref="ObservationIds"/>, adds
    /// one to <see cref="RepeatCount"/> and moves <see cref="LastOccurredAt"/>. Nothing else changes and no event is
    /// recorded: a repeat is not a lifecycle change. A hit whose observation the alert already holds changes nothing.
    /// </summary>
    /// <param name="hit">The hit.</param>
    /// <returns>
    /// The repeat count, <see cref="DomainError.InvalidTransition"/> once the alert is resolved, or
    /// <see cref="DomainError.ValidationFailed"/> on <c>hit</c> for a hit of another case or rule.
    /// </returns>
    public Result<int> RecordRepeat(RuleHit hit)
    {
        ArgumentNullException.ThrowIfNull(hit);

        if (hit.CaseId != CaseId || !string.Equals(hit.Rule.Id, RuleId, StringComparison.Ordinal))
        {
            return new DomainError.ValidationFailed("hit", "A repeat must be a hit of the alert's rule for the alert's case.");
        }

        if (IsResolved)
        {
            return new DomainError.InvalidTransition(EntityName, Id, Status.ToString(), "Repeat");
        }

        if (HasSeen(hit.ObservationId))
        {
            return RepeatCount;
        }

        _observationIds.Add(hit.ObservationId);
        RepeatCount++;
        if (hit.EvaluatedAt > LastOccurredAt)
        {
            LastOccurredAt = hit.EvaluatedAt;
        }

        return RepeatCount;
    }

    /// <summary>
    /// Ends the alert's role as its case's de-duplication target for its rule (<see cref="DeduplicationKey"/>), because a
    /// newer alert of the same rule takes it over. The alert itself, its status and its version of the facts stay as they
    /// are. Does nothing when the alert holds no key.
    /// </summary>
    public void StopDeduplicating() => DeduplicationKey = null;

    /// <summary>Acknowledges the alert: Open → Acknowledged, and records <see cref="AlertAcknowledged"/>.</summary>
    /// <param name="actor">The subject of the user who acknowledges it, from the validated token.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The transition, or <see cref="DomainError.InvalidTransition"/>.</returns>
    public Result<Transition<AlertStatus>> Acknowledge(string actor, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actor);

        if (TargetStatus(Status, AlertAction.Acknowledge) is not { } target)
        {
            return Refused(AlertAction.Acknowledge);
        }

        var from = Status;
        Status = target;
        AcknowledgedAt = now;
        AcknowledgedBy = actor;
        Raise(new AlertAcknowledged(Id, now));
        return new Transition<AlertStatus>(from, target);
    }

    /// <summary>
    /// Resolves the alert with a note: Open or Acknowledged → Resolved, and records <see cref="AlertResolved"/>. A resolved
    /// rule alert absorbs no more repeats, so the next hit of its rule raises a new alert.
    /// </summary>
    /// <param name="note">What was done about it. Stored on the alert, never in the event.</param>
    /// <param name="actor">The subject of the user who resolves it, from the validated token.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The transition, or <see cref="DomainError.InvalidTransition"/>.</returns>
    public Result<Transition<AlertStatus>> Resolve(ResolutionNote note, string actor, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(note);
        ArgumentException.ThrowIfNullOrWhiteSpace(actor);

        if (TargetStatus(Status, AlertAction.Resolve) is not { } target)
        {
            return Refused(AlertAction.Resolve);
        }

        var from = Status;
        Status = target;
        ResolvedAt = now;
        ResolvedBy = actor;
        ResolutionNote = note.Value;
        DeduplicationKey = null;
        Raise(new AlertResolved(Id, now));
        return new Transition<AlertStatus>(from, target);
    }

    /// <summary>Gets when the alert is due for escalation: raised at plus the SLA for a Critical alert, otherwise never.</summary>
    /// <param name="acknowledgementSla">How long a Critical alert may stay unacknowledged.</param>
    /// <returns>The instant, or <see langword="null"/> for an alert that is not Critical.</returns>
    public DateTimeOffset? EscalationDueAt(TimeSpan acknowledgementSla) =>
        Severity == Severity.Critical ? RaisedAt + acknowledgementSla : null;

    /// <summary>
    /// Escalates an Open Critical alert that nobody acknowledged within the SLA: records <see cref="EscalatedAt"/> and
    /// <see cref="AlertEscalated"/>; the status stays Open. Idempotent: an escalated alert answers
    /// <see cref="AlreadyEscalated"/> and changes nothing.
    /// </summary>
    /// <param name="acknowledgementSla">How long a Critical alert may stay unacknowledged.</param>
    /// <param name="now">The current time.</param>
    /// <returns>What happened (<see cref="EscalateResult"/>).</returns>
    public EscalateResult Escalate(TimeSpan acknowledgementSla, DateTimeOffset now)
    {
        if (EscalatedAt is { } escalatedAt)
        {
            return new AlreadyEscalated(escalatedAt);
        }

        if (TargetStatus(Status, AlertAction.Escalate) is null)
        {
            return Refused(AlertAction.Escalate);
        }

        if (EscalationDueAt(acknowledgementSla) is not { } dueAt)
        {
            return new DomainError.RuleViolated(
                "alert.escalation-needs-critical",
                "Only a Critical alert is escalated when nobody acknowledges it.");
        }

        if (now < dueAt)
        {
            return new EscalationNotDue(dueAt);
        }

        EscalatedAt = now;
        Raise(new AlertEscalated(Id, now));
        return new EscalationRecorded(now);
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];

    private DomainError.InvalidTransition Refused(AlertAction action) =>
        new(EntityName, Id, Status.ToString(), action.ToString());
}
