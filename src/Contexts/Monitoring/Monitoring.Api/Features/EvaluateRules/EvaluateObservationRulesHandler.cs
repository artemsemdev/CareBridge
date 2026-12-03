using Microsoft.EntityFrameworkCore;
using Monitoring.Api.Infrastructure.Persistence;
using Monitoring.Api.Infrastructure.Telemetry;
using Monitoring.Domain.Observations;
using Monitoring.Domain.Rules;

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
/// with the inbox, so whatever the port writes (#72's alerts and their events) commits with the handled message.
/// </para>
/// </remarks>
public sealed partial class EvaluateObservationRulesHandler
{
    /// <summary>Handles the command.</summary>
    /// <param name="message">The command.</param>
    /// <param name="db">The context, in the handler's transaction.</param>
    /// <param name="rules">The rule catalog.</param>
    /// <param name="hits">The port that receives the hits.</param>
    /// <param name="clock">The clock, at the database's precision.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the hits are handed over.</returns>
    public static async Task HandleAsync(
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
        if (found.Count > 0)
        {
            await hits.HandleAsync(found, cancellationToken);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Rule evaluation could not find {Missing} of its {Expected} observations; it evaluated the others.")]
    private static partial void LogMissingObservations(ILogger logger, int missing, int expected);
}
