using Microsoft.EntityFrameworkCore;
using Monitoring.Api.Infrastructure.Persistence;
using Monitoring.Api.Infrastructure.Telemetry;
using Monitoring.Domain.Observations;
using Monitoring.Domain.Rules;
using Npgsql;
using Wolverine;
using Wolverine.ErrorHandling;
using Wolverine.Runtime.Handlers;

namespace Monitoring.Api.Features.EvaluateRules;

/// <summary>
/// Evaluates stored observations against every rule (<see cref="RuleCatalog.Evaluate"/>) and hands the hits to the
/// <see cref="IRuleHitHandler"/> port. It runs on the durable local queue <see cref="RuleEvaluationQueue.Name"/>, after the
/// ingestion request has committed and answered, so the cost of the rules never counts against ingestion's latency.
/// </summary>
/// <remarks>
/// <para>
/// It loads the observations by id, then what the trend rules need (<see cref="RuleCatalog.HistoryNeeded"/>: per case, the
/// readings of the trend's type within the longest window around the new ones), and evaluates. Every observation
/// committed before the handler runs is visible to it, so readings of a case that arrive in separate requests, in any
/// order, are each evaluated against the others (see <see cref="TrendRule"/>).
/// </para>
/// <para>
/// A Wolverine message handler. It is public, like every type in its signature, because Wolverine compiles the code that
/// calls it into another assembly. Taking the <see cref="MonitoringDbContext"/> makes Wolverine run it in one transaction
/// with the inbox: the port writes the alerts on the same context and returns their messages, which the handler cascades
/// into the outbox, so the alerts, their events and the handled message commit together.
/// </para>
/// </remarks>
public sealed partial class EvaluateObservationRulesHandler
{
    /// <summary>
    /// The pauses before each retry of an evaluation that lost a race for an alert (<see cref="RaiseAlerts.RuleHitAlerting"/>):
    /// short and many, because every lost race means another evaluation of the same case and rule committed, so the next
    /// attempt finds its alert. Other failures follow the messaging building block's policy.
    /// </summary>
    public static readonly TimeSpan[] LostRaceRetryDelays =
    [
        TimeSpan.FromMilliseconds(50),
        TimeSpan.FromMilliseconds(100),
        TimeSpan.FromMilliseconds(200),
        TimeSpan.FromMilliseconds(400),
        TimeSpan.FromMilliseconds(800),
        TimeSpan.FromSeconds(1.5),
    ];

    /// <summary>
    /// Wolverine calls this when it builds the handler: a lost race for an alert (a unique violation on the case's current
    /// alert, or a concurrent update of it) is retried more often and sooner than other failures, then dead-lettered.
    /// </summary>
    /// <param name="chain">The handler chain.</param>
    public static void Configure(HandlerChain chain)
    {
        ArgumentNullException.ThrowIfNull(chain);

        chain.OnException<DbUpdateConcurrencyException>()
            .Or<DbUpdateException>(exception => exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            .RetryWithCooldown(LostRaceRetryDelays)
            .Then.MoveToErrorQueue();
    }

    /// <summary>Handles the command.</summary>
    /// <param name="message">The command.</param>
    /// <param name="db">The context, in the handler's transaction.</param>
    /// <param name="rules">The rule catalog.</param>
    /// <param name="hits">The port that receives the hits.</param>
    /// <param name="clock">The clock, at the database's precision.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The messages the port's alerts send: <c>alert-raised</c> and scheduled escalations, or none.</returns>
    public static async Task<OutgoingMessages> HandleAsync(
        EvaluateObservationRules message,
        MonitoringDbContext db,
        RuleCatalog rules,
        IRuleHitHandler hits,
        TimeProvider clock,
        ILogger<EvaluateObservationRulesHandler> logger,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(hits);
        ArgumentNullException.ThrowIfNull(clock);

        using var activity = MonitoringTelemetry.ActivitySource.StartActivity("EvaluateObservationRules");
        activity?.SetTag(MonitoringTelemetry.ObservationCountAttribute, message.ObservationIds.Count);

        Guid[] ids = [.. message.ObservationIds];
        var recorded = await db.Observations.AsNoTracking().Where(observation => ids.Contains(observation.Id)).ToListAsync(cancellationToken);
        if (recorded.Count != ids.Length)
        {
            // The command is staged in the transaction that stores the observations, and observations are never deleted.
            LogMissingObservations(logger, ids.Length - recorded.Count, ids.Length);
        }

        var history = new List<Observation>();
        foreach (var window in rules.HistoryNeeded(recorded))
        {
            var (caseId, type, from, to) = (window.CaseId, window.ObservationType, window.From, window.To);
            history.AddRange(await db.Observations.AsNoTracking()
                .Where(observation => observation.CaseId == caseId && observation.Type == type && observation.EffectiveAt >= from && observation.EffectiveAt <= to)
                .ToListAsync(cancellationToken));
        }

        var found = rules.Evaluate(recorded, history, clock.GetUtcNow());
        activity?.SetTag(MonitoringTelemetry.RuleHitCountAttribute, found.Count);
        return found.Count > 0
            ? await hits.HandleAsync(found, db, cancellationToken)
            : new OutgoingMessages();
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Rule evaluation could not find {Missing} of its {Expected} observations; it evaluated the others.")]
    private static partial void LogMissingObservations(ILogger logger, int missing, int expected);
}
