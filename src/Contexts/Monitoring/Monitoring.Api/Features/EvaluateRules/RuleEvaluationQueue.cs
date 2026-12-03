using Monitoring.Api.Infrastructure.Persistence;
using Monitoring.Domain.Observations;
using Wolverine;
using Wolverine.EntityFrameworkCore;

namespace Monitoring.Api.Features.EvaluateRules;

/// <summary>
/// The hand-off from ingestion to rule evaluation (ADR-014): a durable local Wolverine queue, fed through the same EF
/// Core outbox as <c>observation-recorded</c>. <see cref="EnqueueAsync"/> stages an <see cref="EvaluateObservationRules"/>
/// in the request's unit of work, so the observations and the command are committed in one transaction: a stored
/// observation is always evaluated, one that was not stored never is, and the request never waits for the rules.
/// </summary>
/// <remarks>
/// <para>
/// After the commit Wolverine hands the command to the local queue in the same process; the envelope is already in
/// <c>wolverine.wolverine_incoming_envelopes</c> (the durable inbox), so if the process stops before the handler finishes,
/// the durability agent of this or another replica runs it again. The handler follows the messaging building block's
/// error policy: retried in-process (200 ms, then 1 s), then dead-lettered into <c>wolverine_dead_letters</c>, where the
/// dead-letter monitor counts it (docs/developer/messaging.md §7 and §8).
/// </para>
/// <para>
/// The only Wolverine type in the context's features: endpoints and the ingestion path depend on this class, not on the
/// messaging library.
/// </para>
/// </remarks>
/// <param name="outbox">Wolverine's outbox for the request's <see cref="MonitoringDbContext"/>, shared with the unit of work.</param>
internal sealed class RuleEvaluationQueue(IDbContextOutbox<MonitoringDbContext> outbox)
{
    /// <summary>The name of the durable local queue.</summary>
    public const string Name = "rule-evaluation";

    /// <summary>Routes <see cref="EvaluateObservationRules"/> to the durable local queue.</summary>
    /// <param name="wolverine">The Wolverine options.</param>
    public static void Configure(WolverineOptions wolverine)
    {
        ArgumentNullException.ThrowIfNull(wolverine);

        wolverine.PublishMessage<EvaluateObservationRules>().ToLocalQueue(Name);
        wolverine.LocalQueue(Name).UseDurableInbox();
    }

    /// <summary>Stages the evaluation of stored observations in the current unit of work; it runs once that commits.</summary>
    /// <param name="observations">The observations the unit of work stores.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the command is staged.</returns>
    public ValueTask EnqueueAsync(IReadOnlyCollection<Observation> observations, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(observations);
        cancellationToken.ThrowIfCancellationRequested();

        return outbox.SendAsync(new EvaluateObservationRules([.. observations.Select(observation => observation.Id)]));
    }
}
