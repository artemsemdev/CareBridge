using System.Collections.Concurrent;
using CareBridge.Bff.Configuration;
using Microsoft.Extensions.Options;

namespace CareBridge.Bff.AccessAudit;

/// <summary>
/// The aggregation of access events (#85): a user's reads of one case are audited once per window
/// (<see cref="BffAccessAuditOptions.Window"/>, 5 minutes by default), the first read opening it. Opening a case reads
/// the case, its plan, its observations, alerts, tasks and appointments and its timeline at once, and the SPA re-reads
/// them on focus, on a live update and on every tab: without the window one visit would be a dozen records.
/// </summary>
/// <remarks>
/// <para>
/// Per BFF process, in memory: it runs as one replica (live updates, ADR-020), so this is the BFF's whole window. A
/// restart starts every window afresh (one more record, never one fewer), and with more replicas each would audit the
/// first read it serves. Concurrent reads race safely: exactly one of them opens the window.
/// </para>
/// <para>
/// Bounded: expired windows are swept when the table grows past <see cref="SweepThreshold"/>. A table that is still full
/// of open windows after a sweep never suppresses a record: the read is audited (fail open towards the audit log).
/// </para>
/// </remarks>
/// <param name="options">The BFF options.</param>
/// <param name="clock">The clock.</param>
internal sealed class AccessWindow(IOptions<BffOptions> options, TimeProvider clock)
{
    /// <summary>The number of open windows above which expired ones are swept.</summary>
    public const int SweepThreshold = 50_000;

    private readonly TimeSpan _window = options.Value.AccessAudit.Window;
    private readonly ConcurrentDictionary<(Guid UserId, Guid CaseId), DateTimeOffset> _openUntil = new();
    private readonly Lock _sweep = new();

    /// <summary>Gets the number of windows held, open or expired.</summary>
    public int Count => _openUntil.Count;

    /// <summary>
    /// Opens the window of a user and a case if none is open: <see langword="true"/> when this read is to be audited.
    /// </summary>
    /// <param name="userId">The reader.</param>
    /// <param name="caseId">The case.</param>
    /// <returns><see langword="true"/> for the first read in the window.</returns>
    public bool TryOpen(Guid userId, Guid caseId)
    {
        if (_window <= TimeSpan.Zero)
        {
            return true;
        }

        var now = clock.GetUtcNow();
        var key = (userId, caseId);
        // Lost races retry: the next pass sees the window the winner opened and returns false.
        while (true)
        {
            if (_openUntil.TryGetValue(key, out var until))
            {
                if (until > now)
                {
                    return false;
                }

                if (_openUntil.TryUpdate(key, now + _window, until))
                {
                    break;
                }
            }
            else if (_openUntil.TryAdd(key, now + _window))
            {
                break;
            }
        }

        if (_openUntil.Count > SweepThreshold)
        {
            Sweep(now);
        }

        return true;
    }

    private void Sweep(DateTimeOffset now)
    {
        if (!_sweep.TryEnter())
        {
            return;
        }

        try
        {
            foreach (var (key, until) in _openUntil)
            {
                if (until <= now)
                {
                    _openUntil.TryRemove(new KeyValuePair<(Guid, Guid), DateTimeOffset>(key, until));
                }
            }

            // Still full of open windows: forget them all rather than grow without bound. The next reads are audited again.
            if (_openUntil.Count > SweepThreshold)
            {
                _openUntil.Clear();
            }
        }
        finally
        {
            _sweep.Exit();
        }
    }
}
