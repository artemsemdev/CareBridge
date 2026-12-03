using Monitoring.Api.Infrastructure.Persistence;
using Monitoring.Domain.Rules;
using Wolverine;

namespace Monitoring.Api.Features.EvaluateRules;

/// <summary>
/// The port that receives what rule evaluation found: the application boundary between the rules engine (#70) and the
/// alert lifecycle (#72). Evaluation calls it once per <see cref="EvaluateObservationRules"/>, inside the handler's
/// transaction, with every hit of the evaluated observations, and only when there is at least one.
/// </summary>
/// <remarks>
/// <para>
/// The implementation is <see cref="RaiseAlerts.RuleHitAlerting"/>: it de-duplicates the hits into alerts, saves them on
/// the handler's <see cref="MonitoringDbContext"/> and returns what the alerts send (<c>alert-raised</c>, scheduled
/// escalations), which the handler cascades. Wolverine commits the alerts, the messages and the handled envelope in one
/// transaction, so a hit becomes an alert exactly when the evaluation commits. The context is passed in rather than
/// injected, so the port always writes in the handler's transaction, whatever Wolverine's code generation decides.
/// </para>
/// <para>
/// A hit can be delivered more than once: the evaluation is retried after a failure, and the trend rule reports an
/// anchor again when a late reading becomes its baseline. An implementation must be idempotent for the same rule and
/// observation. If it throws, the evaluation is retried and, after the last retry, dead-lettered.
/// </para>
/// </remarks>
public interface IRuleHitHandler
{
    /// <summary>Handles the hits of one evaluation.</summary>
    /// <param name="hits">The hits, at least one.</param>
    /// <param name="db">The evaluation handler's context, in its transaction.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The messages to send when the transaction commits.</returns>
    Task<OutgoingMessages> HandleAsync(IReadOnlyList<RuleHit> hits, MonitoringDbContext db, CancellationToken cancellationToken);
}
