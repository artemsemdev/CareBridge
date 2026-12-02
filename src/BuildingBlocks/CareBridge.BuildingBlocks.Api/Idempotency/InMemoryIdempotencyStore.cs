using System.Collections.Concurrent;

namespace CareBridge.BuildingBlocks.Api.Idempotency;

/// <summary>
/// An in-process <see cref="IIdempotencyStore"/>. Reservations are atomic within one process only, so it fits local
/// development, tests and a single replica. Expired entries are removed lazily and by a periodic sweep.
/// </summary>
public sealed class InMemoryIdempotencyStore(TimeProvider timeProvider) : IIdempotencyStore
{
    private static readonly TimeSpan SweepInterval = TimeSpan.FromMinutes(1);

    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private long _nextSweepTicks;

    /// <inheritdoc />
    public ValueTask<IdempotencyRecord?> GetAsync(string key, CancellationToken cancellationToken)
    {
        if (_entries.TryGetValue(key, out var entry))
        {
            if (!IsExpired(entry))
            {
                return ValueTask.FromResult<IdempotencyRecord?>(entry.Record);
            }

            _entries.TryRemove(new KeyValuePair<string, Entry>(key, entry));
        }

        return ValueTask.FromResult<IdempotencyRecord?>(null);
    }

    /// <inheritdoc />
    public ValueTask<bool> TryReserveAsync(
        string key, string fingerprint, DateTimeOffset expiresAt, CancellationToken cancellationToken)
    {
        SweepIfDue();

        var reservation = new Entry(new IdempotencyRecord(fingerprint, Response: null), expiresAt);
        while (true)
        {
            if (_entries.TryAdd(key, reservation))
            {
                return ValueTask.FromResult(true);
            }

            if (!_entries.TryGetValue(key, out var existing))
            {
                continue;
            }

            if (!IsExpired(existing))
            {
                return ValueTask.FromResult(false);
            }

            if (_entries.TryUpdate(key, reservation, existing))
            {
                return ValueTask.FromResult(true);
            }
        }
    }

    /// <inheritdoc />
    public ValueTask CompleteAsync(
        string key, string fingerprint, IdempotentResponse response, DateTimeOffset expiresAt, CancellationToken cancellationToken)
    {
        _entries[key] = new Entry(new IdempotencyRecord(fingerprint, response), expiresAt);
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask ReleaseAsync(string key, CancellationToken cancellationToken)
    {
        _entries.TryRemove(key, out _);
        return ValueTask.CompletedTask;
    }

    private bool IsExpired(Entry entry) => entry.ExpiresAt <= timeProvider.GetUtcNow();

    private void SweepIfDue()
    {
        var now = timeProvider.GetUtcNow();
        var due = Interlocked.Read(ref _nextSweepTicks);
        if (now.UtcTicks < due
            || Interlocked.CompareExchange(ref _nextSweepTicks, (now + SweepInterval).UtcTicks, due) != due)
        {
            return;
        }

        foreach (var pair in _entries)
        {
            if (pair.Value.ExpiresAt <= now)
            {
                _entries.TryRemove(pair);
            }
        }
    }

    private sealed record Entry(IdempotencyRecord Record, DateTimeOffset ExpiresAt);
}
