using Monitoring.Domain.Observations;

namespace Monitoring.Domain.Rules;

/// <summary>
/// A rule found something about a reading: which rule (id and version), how severe, for which case, observation type and
/// observation, and the evidence. A hit is the input of the alert lifecycle (#72), which de-duplicates hits into alerts;
/// it is not an alert itself and carries no lifecycle.
/// </summary>
/// <remarks>
/// The title and description are meant for the clinician's screen and contain the reading, so they are PHI: never log
/// them, put them in a metric tag or in an integration event. Logs name the rule, the severity and the ids.
/// </remarks>
public sealed class RuleHit
{
    internal RuleHit(
        RuleReference rule,
        Severity severity,
        ObservationType observationType,
        Guid caseId,
        Guid observationId,
        string title,
        string description,
        RuleEvidence evidence,
        DateTimeOffset evaluatedAt)
    {
        Rule = rule;
        Severity = severity;
        ObservationType = observationType;
        CaseId = caseId;
        ObservationId = observationId;
        Title = title;
        Description = description;
        Evidence = evidence;
        EvaluatedAt = evaluatedAt;
    }

    /// <summary>Gets the rule and the version of its definition that produced the hit.</summary>
    public RuleReference Rule { get; }

    /// <summary>Gets how severe the hit is: the most severe band or criterion that matched.</summary>
    public Severity Severity { get; }

    /// <summary>Gets the type of the readings the rule looked at.</summary>
    public ObservationType ObservationType { get; }

    /// <summary>Gets the case the readings belong to.</summary>
    public Guid CaseId { get; }

    /// <summary>
    /// Gets the observation the hit is about: the reading itself for a threshold rule, the latest reading of the window
    /// (the anchor) for a trend rule. With <see cref="Rule"/> it identifies the hit for de-duplication.
    /// </summary>
    public Guid ObservationId { get; }

    /// <summary>Gets a short title, from the band or criterion that matched, for example <c>High heart rate</c>.</summary>
    public string Title { get; }

    /// <summary>Gets a sentence that states the reading and the limit it crossed. Contains the value: PHI.</summary>
    public string Description { get; }

    /// <summary>Gets the readings, limit and window the rule decided on.</summary>
    public RuleEvidence Evidence { get; }

    /// <summary>Gets when the rule was evaluated.</summary>
    public DateTimeOffset EvaluatedAt { get; }

    /// <inheritdoc/>
    public override string ToString() => $"{Rule} {Severity} on observation {ObservationId} of case {CaseId}";
}

/// <summary>
/// What a rule decided on: the readings, the configured limit, and for a trend the change it measured and the window.
/// </summary>
public sealed class RuleEvidence
{
    internal RuleEvidence(IReadOnlyList<EvidenceReading> readings, decimal limit, decimal? change, EvidenceWindow? window)
    {
        Readings = readings;
        Limit = limit;
        Change = change;
        Window = window;
    }

    /// <summary>
    /// Gets the readings, oldest first: the one reading of a threshold hit; the baseline (the lowest reading of the
    /// window) and the anchor (the latest) of a trend hit.
    /// </summary>
    public IReadOnlyList<EvidenceReading> Readings { get; }

    /// <summary>
    /// Gets the limit that was crossed, in the type's unit: the band's limit of a threshold hit, the largest change the
    /// criterion allows (<c>riseAbove</c>) of a trend hit.
    /// </summary>
    public decimal Limit { get; }

    /// <summary>Gets the change a trend rule measured (the anchor minus the baseline), or <see langword="null"/> for a threshold hit.</summary>
    public decimal? Change { get; }

    /// <summary>Gets the window a trend rule looked at, or <see langword="null"/> for a threshold hit.</summary>
    public EvidenceWindow? Window { get; }
}

/// <summary>One reading in a hit's evidence.</summary>
/// <param name="ObservationId">The observation.</param>
/// <param name="Value">The value, in <paramref name="Unit"/>.</param>
/// <param name="Unit">The UCUM unit.</param>
/// <param name="EffectiveAt">When the reading was taken.</param>
public sealed record EvidenceReading(Guid ObservationId, decimal Value, string Unit, DateTimeOffset EffectiveAt)
{
    internal static EvidenceReading Of(Observation observation) =>
        new(observation.Id, observation.Value, observation.Unit, observation.EffectiveAt);
}

/// <summary>The window of a trend hit: from <see cref="Start"/> to <see cref="End"/>, both included.</summary>
/// <param name="Start">The start: the anchor's effective time minus <see cref="Duration"/>.</param>
/// <param name="End">The end: the anchor's effective time.</param>
public sealed record EvidenceWindow(DateTimeOffset Start, DateTimeOffset End)
{
    /// <summary>Gets the length of the window.</summary>
    public TimeSpan Duration => End - Start;
}
