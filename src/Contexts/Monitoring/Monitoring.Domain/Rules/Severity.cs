namespace Monitoring.Domain.Rules;

/// <summary>
/// How urgent a rule hit is, from <see cref="Low"/> to <see cref="Critical"/>. The members are ordered, so a comparison
/// (<c>High &gt; Medium</c>) says which of two hits is more severe. The names are the legacy CareGapEngine's alert
/// severities, which the ported acceptance cases (<c>tests/AcceptanceCases/caregap/threshold-evaluator.json</c>) use.
/// </summary>
public enum Severity
{
    /// <summary>Worth a look at the next routine review. No shipped rule uses it yet; the alert lifecycle (#72) may.</summary>
    Low,

    /// <summary>Review today: an elevated reading, or a slower trend.</summary>
    Medium,

    /// <summary>Act today: a clearly abnormal reading or a fast trend.</summary>
    High,

    /// <summary>Act now: a reading in the range of a clinical emergency.</summary>
    Critical,
}
