using System.Data.Common;
using CareBridge.Bff.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CareBridge.Bff.Sessions;

/// <summary>
/// Deletes sessions whose idle or absolute expiry has passed. The ticket store already refuses an expired session when
/// its cookie comes back; this removes the rows of sessions whose cookie never comes back, so that their tokens do not
/// stay at rest longer than the session.
/// </summary>
internal sealed partial class ExpiredSessionCleaner(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger<ExpiredSessionCleaner> logger) : BackgroundService
{
    /// <summary>How often the clean-up runs.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(10);

    private const int BatchSize = 500;

    /// <summary>Deletes the expired sessions once.</summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The number of deleted sessions.</returns>
    public async Task<int> DeleteExpiredAsync(CancellationToken cancellationToken)
    {
        var deleted = 0;
        var now = timeProvider.GetUtcNow();
        while (true)
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<BffDbContext>();

            // Loaded and removed in batches rather than ExecuteDelete, so the same code runs on every EF Core provider.
            var expired = await db.UserSessions
                .Where(session => session.ExpiresAt <= now || session.AbsoluteExpiresAt <= now)
                .OrderBy(session => session.ExpiresAt)
                .Take(BatchSize)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            if (expired.Count == 0)
            {
                return deleted;
            }

            db.UserSessions.RemoveRange(expired);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            deleted += expired.Count;
        }
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval, timeProvider);
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                var deleted = await DeleteExpiredAsync(stoppingToken).ConfigureAwait(false);
                if (deleted > 0)
                {
                    LogDeleted(logger, deleted);
                }
            }
            catch (Exception exception) when (exception is DbException or DbUpdateException or InvalidOperationException or TimeoutException)
            {
                // The next tick tries again; an unreachable database must not stop the BFF.
                LogFailed(logger, exception);
            }
        }
    }

    [LoggerMessage(EventId = 10, Level = LogLevel.Information, Message = "Deleted {Count} expired BFF sessions.")]
    private static partial void LogDeleted(ILogger logger, int count);

    [LoggerMessage(EventId = 11, Level = LogLevel.Warning, Message = "Deleting expired BFF sessions failed; retrying at the next interval.")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
