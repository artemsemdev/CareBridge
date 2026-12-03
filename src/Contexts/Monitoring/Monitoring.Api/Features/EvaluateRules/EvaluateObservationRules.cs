namespace Monitoring.Api.Features.EvaluateRules;

/// <summary>
/// The command that hands stored observations to rule evaluation: one per ingestion request, with every observation the
/// request stored. It never leaves the process: it goes to the durable local queue <see cref="RuleEvaluationQueue.Name"/>,
/// staged in the same transaction as the observations (<see cref="RuleEvaluationQueue"/>), and
/// <see cref="EvaluateObservationRulesHandler"/> handles it after the commit.
/// </summary>
/// <remarks>
/// It carries ids only, never a reading: the handler loads the observations, so the message stored in the inbox table is
/// PHI-free. Public, because Wolverine compiles the code that calls its handler into another assembly.
/// </remarks>
/// <param name="ObservationIds">The stored observations, 1 to 500 (a batch).</param>
public sealed record EvaluateObservationRules(IReadOnlyList<Guid> ObservationIds);
