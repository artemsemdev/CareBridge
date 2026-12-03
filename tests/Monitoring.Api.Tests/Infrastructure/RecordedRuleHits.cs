using System.Collections.Concurrent;
using CareBridge.BuildingBlocks.Testing.Waiting;
using Monitoring.Api.Features.EvaluateRules;
using Monitoring.Api.Features.RaiseAlerts;
using Monitoring.Api.Infrastructure.Persistence;
using Monitoring.Domain.Rules;
using Wolverine;

namespace Monitoring.Api.Tests.Infrastructure;

/// <summary>
/// The rule hits the API's evaluation handed to the <see cref="IRuleHitHandler"/> port, by case. A test waits for the hits
/// of its own case, so tests that share the host never see each other's. <see cref="Hold"/> keeps the port from
/// returning for one case, which shows that a request does not wait for the rules.
/// </summary>
/// <remarks>Public, like every type Wolverine builds for a handler: it compiles that code into another assembly.</remarks>
public sealed class RecordedRuleHits
{
    private readonly ConcurrentDictionary<Guid, ConcurrentQueue<RuleHit>> _byCase = new();

    private readonly ConcurrentDictionary<Guid, TaskCompletionSource> _held = new();

    private readonly ConcurrentDictionary<Guid, bool> _waiting = new();

    /// <summary>Gets the hits recorded so far for a case.</summary>
    /// <param name="caseId">The case.</param>
    /// <returns>The hits, in the order the port received them.</returns>
    public IReadOnlyList<RuleHit> For(Guid caseId) =>
        _byCase.TryGetValue(caseId, out var hits) ? [.. hits] : [];

    /// <summary>Waits until the hits of a case meet a condition.</summary>
    /// <param name="caseId">The case.</param>
    /// <param name="until">The condition.</param>
    /// <param name="because">What the test waits for.</param>
    /// <returns>The hits that met the condition.</returns>
    public Task<IReadOnlyList<RuleHit>> WaitForAsync(Guid caseId, Func<IReadOnlyList<RuleHit>, bool> until, string because) =>
        Eventually.ReturnsAsync(
            _ => Task.FromResult(For(caseId)),
            until,
            TimeSpan.FromSeconds(30),
            because,
            cancellationToken: TestContext.Current.CancellationToken);

    /// <summary>Keeps the port from returning for a case's hits until the returned handle is disposed.</summary>
    /// <param name="caseId">The case.</param>
    /// <returns>The handle that releases the case.</returns>
    public IDisposable Hold(Guid caseId)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _held[caseId] = gate;
        return new Release(() =>
        {
            _held.TryRemove(caseId, out _);
            gate.TrySetResult();
        });
    }

    /// <summary>Gets whether the port has received a case's hits and is holding them.</summary>
    /// <param name="caseId">The case.</param>
    /// <returns><see langword="true"/> when the hits are waiting at the gate.</returns>
    public bool IsWaiting(Guid caseId) => _waiting.ContainsKey(caseId);

    /// <summary>Records hits, after waiting for every held case among them.</summary>
    /// <param name="hits">The hits.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the hits are recorded.</returns>
    internal async Task RecordAsync(IReadOnlyList<RuleHit> hits, CancellationToken cancellationToken)
    {
        foreach (var caseId in hits.Select(hit => hit.CaseId).Distinct())
        {
            if (_held.TryGetValue(caseId, out var gate))
            {
                _waiting[caseId] = true;
                await gate.Task.WaitAsync(cancellationToken);
                _waiting.TryRemove(caseId, out _);
            }
        }

        foreach (var hit in hits)
        {
            _byCase.GetOrAdd(hit.CaseId, _ => new ConcurrentQueue<RuleHit>()).Enqueue(hit);
        }
    }

    private sealed class Release(Action release) : IDisposable
    {
        public void Dispose() => release();
    }
}

/// <summary>
/// The port as the API tests see it: the production <see cref="RuleHitAlerting"/> (log, metric, alerts) and then
/// <see cref="RecordedRuleHits"/>, inside the evaluation's transaction.
/// </summary>
/// <param name="recorded">The recorded hits.</param>
/// <param name="inner">The production handler.</param>
public sealed class RecordingRuleHitHandler(RecordedRuleHits recorded, RuleHitAlerting inner) : IRuleHitHandler
{
    /// <inheritdoc />
    public async Task<OutgoingMessages> HandleAsync(IReadOnlyList<RuleHit> hits, MonitoringDbContext db, CancellationToken cancellationToken)
    {
        var outgoing = await inner.HandleAsync(hits, db, cancellationToken);
        await recorded.RecordAsync(hits, cancellationToken);
        return outgoing;
    }
}
