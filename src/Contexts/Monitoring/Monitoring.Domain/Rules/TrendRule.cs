using Monitoring.Domain.Observations;

namespace Monitoring.Domain.Rules;

/// <summary>
/// One criterion of a <see cref="TrendRule"/>: a rise of more than <see cref="RiseAbove"/> within <see cref="Window"/> is
/// at least <see cref="Severity"/>. For weight: more than 2 kg within 48 hours.
/// </summary>
public sealed class TrendCriterion
{
    internal TrendCriterion(Severity severity, TimeSpan window, decimal riseAbove, string title)
    {
        Severity = severity;
        Window = window;
        RiseAbove = riseAbove;
        Title = title;
    }

    /// <summary>Gets the severity of a rise that meets the criterion.</summary>
    public Severity Severity { get; }

    /// <summary>Gets how far back from the anchor reading the window reaches. Both ends are included.</summary>
    public TimeSpan Window { get; }

    /// <summary>Gets the largest rise that is not a hit, in the type's unit: the rise must be strictly greater.</summary>
    public decimal RiseAbove { get; }

    /// <summary>Gets the title of a hit on this criterion.</summary>
    public string Title { get; }
}

/// <summary>
/// The readings a trend rule needs to evaluate some new readings of a case: every reading of the case and type from
/// <see cref="From"/> to <see cref="To"/>, both included.
/// </summary>
/// <param name="CaseId">The case.</param>
/// <param name="ObservationType">The observation type.</param>
/// <param name="From">The earliest effective time needed.</param>
/// <param name="To">The latest effective time needed.</param>
public sealed record HistoryWindow(Guid CaseId, ObservationType ObservationType, DateTimeOffset From, DateTimeOffset To);

/// <summary>
/// A rise of a case's readings of one type within a window, for example a weight gain of more than 2 kg in 48 hours or
/// more than 2.5 kg in 7 days, the heart-failure guideline pattern of fluid retention.
/// </summary>
/// <remarks>
/// <para><b>How the rise is measured.</b> For a reading <i>A</i> (the anchor) and a criterion with window <i>W</i>:</para>
/// <list type="bullet">
/// <item>the window is every reading of the same case and type whose effective time <i>t</i> satisfies
/// <c>A.t - W &lt;= t &lt;= A.t</c>, both ends included and <i>A</i> itself included;</item>
/// <item>the baseline is the window's lowest reading (the earliest of equal lowest values, then the lowest id);</item>
/// <item>the rise is <c>A.value - baseline.value</c>, never negative because <i>A</i> is in its own window;</item>
/// <item>the criterion is met when the rise is strictly greater than <see cref="TrendCriterion.RiseAbove"/>.</item>
/// </list>
/// <para>
/// The rule uses effective times, never the order readings arrived in, and every reading is an anchor of its own window.
/// When several criteria are met, the most severe one wins (the shortest window on a tie), so an anchor has at most one
/// hit per rule.
/// </para>
/// <para>
/// <b>Readings that arrive late or in a batch.</b> A new reading can complete a hit in two ways: as the anchor (it is
/// the heavier, later reading) or as the baseline of a later reading that is already stored (a lighter, earlier reading
/// that arrives late). <see cref="Evaluate"/> therefore looks at the new readings and at every stored reading up to
/// <see cref="MaxWindow"/> after one of them, and reports a hit when a new reading is its anchor or the baseline of its
/// most severe criterion. Since readings are never deleted, a rise can only grow as readings arrive. So whatever the order
/// and batching of arrival, the anchors reported over time are exactly the anchors that evaluating the whole history at
/// once makes hits, each reported at least once at its final severity. An anchor is reported again only when a new
/// reading becomes that baseline, for example a late reading that lowers it or moves the anchor from the 7-day to the
/// 48-hour criterion. The alert lifecycle (#72) de-duplicates.
/// </para>
/// </remarks>
public sealed class TrendRule
{
    internal TrendRule(RuleReference reference, string title, ObservationType observationType, string basis, IReadOnlyList<TrendCriterion> criteria)
    {
        Reference = reference;
        Title = title;
        ObservationType = observationType;
        Basis = basis;

        // Most severe first, then the shortest window, so the first criterion met is the one that wins.
        Criteria = [.. criteria.OrderByDescending(criterion => criterion.Severity).ThenBy(criterion => criterion.Window)];
        MaxWindow = criteria.Max(criterion => criterion.Window);
    }

    /// <summary>Gets the rule's id and version.</summary>
    public RuleReference Reference { get; }

    /// <summary>Gets what the rule checks, for people.</summary>
    public string Title { get; }

    /// <summary>Gets the observation type whose readings the rule follows.</summary>
    public ObservationType ObservationType { get; }

    /// <summary>Gets where the criteria come from.</summary>
    public string Basis { get; }

    /// <summary>Gets the criteria, most severe first.</summary>
    public IReadOnlyList<TrendCriterion> Criteria { get; }

    /// <summary>Gets the longest window of any criterion.</summary>
    public TimeSpan MaxWindow { get; }

    /// <summary>
    /// Gets the readings needed to evaluate new readings: per case, every reading of the type from
    /// <see cref="MaxWindow"/> before the earliest new reading to <see cref="MaxWindow"/> after the latest.
    /// </summary>
    /// <param name="recorded">The new readings, of any type.</param>
    /// <returns>One window per case that has new readings of the rule's type.</returns>
    public IReadOnlyList<HistoryWindow> HistoryNeeded(IEnumerable<Observation> recorded)
    {
        ArgumentNullException.ThrowIfNull(recorded);

        return
        [
            .. recorded
                .Where(observation => observation.Type == ObservationType)
                .GroupBy(observation => observation.CaseId)
                .Select(byCase => new HistoryWindow(
                    byCase.Key,
                    ObservationType,
                    byCase.Min(observation => observation.EffectiveAt) - MaxWindow,
                    byCase.Max(observation => observation.EffectiveAt) + MaxWindow)),
        ];
    }

    /// <summary>Evaluates new readings against the history of their cases.</summary>
    /// <param name="recorded">The new readings, of any type and case; the rule looks at its own type only.</param>
    /// <param name="history">
    /// The stored readings of the same cases, at least those of <see cref="HistoryNeeded"/>; it may include the new readings
    /// and readings of other types or cases, which are ignored.
    /// </param>
    /// <param name="now">When the rule is evaluated.</param>
    /// <returns>The hits the new readings complete, by case, then by the anchor's effective time.</returns>
    public IReadOnlyList<RuleHit> Evaluate(IEnumerable<Observation> recorded, IEnumerable<Observation> history, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(recorded);
        ArgumentNullException.ThrowIfNull(history);

        var historyOfType = history.Where(observation => observation.Type == ObservationType).ToList();
        var hits = new List<RuleHit>();
        foreach (var byCase in recorded.Where(observation => observation.Type == ObservationType).GroupBy(observation => observation.CaseId))
        {
            hits.AddRange(EvaluateCase([.. byCase], historyOfType.Where(observation => observation.CaseId == byCase.Key), now));
        }

        return hits;
    }

    private IEnumerable<RuleHit> EvaluateCase(List<Observation> recorded, IEnumerable<Observation> history, DateTimeOffset now)
    {
        var triggers = recorded.Select(observation => observation.Id).ToHashSet();
        var readings = history.Concat(recorded)
            .DistinctBy(observation => observation.Id)
            .OrderBy(observation => observation.EffectiveAt)
            .ThenBy(observation => observation.Id)
            .ToList();

        foreach (var anchor in readings)
        {
            var isTrigger = triggers.Contains(anchor.Id);
            if (!isTrigger && !recorded.Exists(trigger => trigger.EffectiveAt <= anchor.EffectiveAt && anchor.EffectiveAt - trigger.EffectiveAt <= MaxWindow))
            {
                // No new reading is in this reading's windows, so its rise has not changed.
                continue;
            }

            var met = Criteria
                .Select(criterion => (criterion, baseline: Baseline(readings, anchor, criterion.Window)))
                .Where(candidate => anchor.Value - candidate.baseline.Value > candidate.criterion.RiseAbove)
                .ToList();

            if (met.Count == 0)
            {
                continue;
            }

            // The most severe criterion met; among equally severe ones, one whose baseline is new, then the shortest.
            var (criterion, baseline) = met
                .Where(candidate => candidate.criterion.Severity == met[0].criterion.Severity)
                .OrderBy(candidate => triggers.Contains(candidate.baseline.Id) ? 0 : 1)
                .First();
            if (isTrigger || triggers.Contains(baseline.Id))
            {
                yield return Hit(anchor, baseline, criterion, now);
            }
        }
    }

    /// <summary>The window's lowest reading: the earliest of equal values, then the lowest id. The anchor is in its window.</summary>
    private static Observation Baseline(List<Observation> readings, Observation anchor, TimeSpan window)
    {
        var start = anchor.EffectiveAt - window;
        return readings
            .Where(reading => reading.EffectiveAt >= start && reading.EffectiveAt <= anchor.EffectiveAt)
            .OrderBy(reading => reading.Value)
            .ThenBy(reading => reading.EffectiveAt)
            .ThenBy(reading => reading.Id)
            .First();
    }

    private RuleHit Hit(Observation anchor, Observation baseline, TrendCriterion criterion, DateTimeOffset now)
    {
        var unit = ObservationType.Unit;
        var rise = anchor.Value - baseline.Value;
        return new RuleHit(
            Reference,
            criterion.Severity,
            ObservationType,
            anchor.CaseId,
            anchor.Id,
            criterion.Title,
            $"{ObservationType.Display} rose by {RuleText.Format(rise)} {unit} within {RuleText.Format(criterion.Window)}, more than "
            + $"{RuleText.Format(criterion.RiseAbove)} {unit}: from {RuleText.Format(baseline.Value)} {unit} on {RuleText.Format(baseline.EffectiveAt)} "
            + $"to {RuleText.Format(anchor.Value)} {unit} on {RuleText.Format(anchor.EffectiveAt)}.",
            new RuleEvidence(
                [EvidenceReading.Of(baseline), EvidenceReading.Of(anchor)],
                criterion.RiseAbove,
                rise,
                new EvidenceWindow(anchor.EffectiveAt - criterion.Window, anchor.EffectiveAt)),
            now);
    }
}
