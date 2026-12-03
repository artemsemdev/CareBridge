using Monitoring.Domain.Rules;

namespace Monitoring.Api.Features.EvaluateRules;

/// <summary>
/// The port that receives what rule evaluation found: the application boundary between the rules engine (#70) and the
/// alert lifecycle (#72). Evaluation calls it once per <see cref="EvaluateObservationRules"/>, inside the handler's
/// transaction, with every hit of the evaluated observations, and only when there is at least one.
/// </summary>
/// <remarks>
/// <para>
/// Until #72, <see cref="LoggingRuleHitHandler"/> records the hits in a structured log and the
/// <c>carebridge.rule_hits.recorded</c> metric. #72 replaces it with the <c>Alert</c> aggregate: it de-duplicates hits
/// (the same rule and anchor observation, or an open alert of the same rule for the case), runs the alert lifecycle and
/// publishes <c>AlertRaised</c>, all in the transaction it is called in, so a hit becomes an alert exactly when the
/// evaluation commits.
/// </para>
/// <para>
/// A hit can be delivered more than once: the evaluation is retried after a failure, and the trend rule reports an
/// anchor again when a late reading becomes its baseline. An implementation must be idempotent for the same rule,
/// version and observation. If it throws, the evaluation is retried and, after the last retry, dead-lettered.
/// </para>
/// </remarks>
public interface IRuleHitHandler
{
    /// <summary>Handles the hits of one evaluation.</summary>
    /// <param name="hits">The hits, at least one.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the hits are handled.</returns>
    Task HandleAsync(IReadOnlyList<RuleHit> hits, CancellationToken cancellationToken);
}
