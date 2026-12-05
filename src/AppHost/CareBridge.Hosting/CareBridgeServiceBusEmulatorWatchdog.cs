using System.Text.RegularExpressions;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Azure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CareBridge.Hosting;

/// <summary>
/// Restarts a Service Bus emulator that does not become healthy, once (#276). The emulator sometimes never passes its
/// health check (<c>/health</c>) after it starts: in CI it is healthy 30 to 41 seconds after its container runs, or not
/// at all, and every context API and the BFF then wait for it until the run times out. A restart sets it up again from
/// scratch (it drops and recreates its databases in its SQL Server on every start), as a developer would from the
/// dashboard.
/// </summary>
/// <remarks>
/// Run mode only. An emulator that exited instead (it gives up when its SQL Server does not answer for about two
/// minutes) is started again the same way. The restart replaces the container and its Docker log, so the stuck
/// attempt's last lines go to the AppHost's log first, then a warning on it and on the emulator's console. It happens at
/// most once: an emulator still unhealthy after it is logged as an error and left alone, so a real failure is not
/// hidden behind retries.
/// </remarks>
public static partial class CareBridgeServiceBusEmulatorWatchdog
{
    /// <summary>
    /// The default time an emulator gets between its container running and its health check passing before it is
    /// restarted: four times the slowest start seen in CI (41 seconds), and well inside the E2E harness's 10 minutes.
    /// </summary>
    public static readonly TimeSpan DefaultRestartAfter = TimeSpan.FromMinutes(3);

    /// <summary>
    /// Restarts the Service Bus emulator once if it is not healthy <paramref name="restartAfter"/> after its container
    /// started. Does nothing when publishing, when the namespace is not an emulator, or when
    /// <paramref name="restartAfter"/> is zero or negative.
    /// </summary>
    /// <param name="serviceBus">The Service Bus namespace, run as the emulator.</param>
    /// <param name="restartAfter">How long the emulator may take to become healthy after its container is running.</param>
    /// <returns>The same resource builder, for chaining.</returns>
    public static IResourceBuilder<AzureServiceBusResource> WithEmulatorRestartWhenStuck(
        this IResourceBuilder<AzureServiceBusResource> serviceBus,
        TimeSpan restartAfter)
    {
        ArgumentNullException.ThrowIfNull(serviceBus);

        if (!serviceBus.ApplicationBuilder.ExecutionContext.IsRunMode || restartAfter <= TimeSpan.Zero)
        {
            return serviceBus;
        }

        var resource = serviceBus.Resource;
        serviceBus.ApplicationBuilder.Eventing.Subscribe<BeforeStartEvent>((@event, cancellationToken) =>
        {
            if (resource.IsEmulator)
            {
                var stopping = @event.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;
                _ = Task.Run(() => WatchAsync(@event.Services, resource, restartAfter, stopping), CancellationToken.None);
            }

            return Task.CompletedTask;
        });

        return serviceBus;
    }

    private static async Task WatchAsync(IServiceProvider services, AzureServiceBusResource emulator, TimeSpan restartAfter, CancellationToken stopping)
    {
        var notifications = services.GetRequiredService<ResourceNotificationService>();
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(CareBridgeServiceBusEmulatorWatchdog).FullName!);
        var console = services.GetRequiredService<ResourceLoggerService>().GetLogger(emulator);
        var seconds = (int)restartAfter.TotalSeconds;

        try
        {
            for (var attempt = 1; ; attempt++)
            {
                // The clock starts when the container runs: before that the emulator waits for its SQL Server, and
                // pulling the images on a fresh machine takes as long as it takes.
                await notifications.WaitForResourceAsync(emulator.Name, KnownResourceStates.Running, stopping).ConfigureAwait(false);
                var started = TimeProvider.System.GetTimestamp();

                using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(stopping))
                {
                    deadline.CancelAfter(restartAfter);
                    try
                    {
                        await notifications.WaitForResourceHealthyAsync(emulator.Name, deadline.Token).ConfigureAwait(false);
                        var elapsed = TimeProvider.System.GetElapsedTime(started);
                        LogHealthy(logger, emulator.Name, (int)elapsed.TotalSeconds);
                        return;
                    }
                    catch (OperationCanceledException) when (!stopping.IsCancellationRequested)
                    {
                        // Not healthy in time: restart it, or give up after the restart.
                    }
                }

                if (attempt > 1)
                {
                    LogStillUnhealthy(logger, emulator.Name, seconds);
                    LogStillUnhealthyOnConsole(console, seconds);
                    return;
                }

                // The restart may replace the container, and its log with it: keep the stuck attempt's last lines in the
                // AppHost's log, which the E2E harness copies to results/aspire.log.
                var tail = await ReadLogTailAsync(services.GetRequiredService<ResourceLoggerService>(), emulator, 60, stopping).ConfigureAwait(false);
                LogStuckConsole(logger, emulator.Name, tail);
                LogRestarting(logger, emulator.Name, seconds);
                LogRestartingOnConsole(console, seconds);

                // A container that has exited meanwhile is started; restart applies to a running one only.
                var exited = notifications.TryGetCurrentState(emulator.Name, out var current)
                    && KnownResourceStates.TerminalStates.Contains(current.Snapshot.State?.Text);
                var result = await services.GetRequiredService<ResourceCommandService>()
                    .ExecuteCommandAsync(emulator, exited ? KnownResourceCommands.StartCommand : KnownResourceCommands.RestartCommand, stopping)
                    .ConfigureAwait(false);
                if (!result.Success)
                {
                    LogRestartFailed(logger, emulator.Name, result.Message);
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            // The AppHost is stopping.
        }
    }

    /// <summary>
    /// The last <paramref name="lines"/> lines the resource has logged, passwords masked: the emulator logs its SQL
    /// connection string, password included, when it sets up its databases.
    /// </summary>
    private static async Task<string> ReadLogTailAsync(ResourceLoggerService logs, IResource resource, int lines, CancellationToken stopping)
    {
        var tail = new Queue<string>();

        // WatchAsync replays what the resource has logged so far, then waits for more: stop shortly after the replay.
        using var replay = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        replay.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            await foreach (var batch in logs.WatchAsync(resource).WithCancellation(replay.Token).ConfigureAwait(false))
            {
                foreach (var line in batch)
                {
                    tail.Enqueue(PasswordValue().Replace(line.Content, "$1***"));
                    if (tail.Count > lines)
                    {
                        tail.Dequeue();
                    }
                }
            }
        }
        catch (OperationCanceledException) when (!stopping.IsCancellationRequested)
        {
            // The replay is over.
        }

        return string.Join(Environment.NewLine, tail);
    }

    [GeneratedRegex(@"\b((?:Password|Pwd)\s*=\s*)[^;'""\s]+", RegexOptions.IgnoreCase)]
    private static partial Regex PasswordValue();

    [LoggerMessage(Level = LogLevel.Warning, Message = "The last lines of the Service Bus emulator '{Resource}' before its restart:\n{Lines}")]
    private static partial void LogStuckConsole(ILogger logger, string resource, string lines);

    [LoggerMessage(Level = LogLevel.Information, Message = "The Service Bus emulator '{Resource}' is healthy {Seconds} s after its container started.")]
    private static partial void LogHealthy(ILogger logger, string resource, int seconds);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The Service Bus emulator '{Resource}' is not healthy {Seconds} s after its container started: restarting it once (#276).")]
    private static partial void LogRestarting(ILogger logger, string resource, int seconds);

    [LoggerMessage(Level = LogLevel.Warning, Message = "CareBridge: the emulator is not healthy {Seconds} s after its container started; restarting it once (#276).")]
    private static partial void LogRestartingOnConsole(ILogger logger, int seconds);

    [LoggerMessage(Level = LogLevel.Error, Message = "The Service Bus emulator '{Resource}' is still not healthy {Seconds} s after its restart. It is not restarted again: its console log has the cause.")]
    private static partial void LogStillUnhealthy(ILogger logger, string resource, int seconds);

    [LoggerMessage(Level = LogLevel.Error, Message = "CareBridge: still not healthy {Seconds} s after the restart; not restarting again (#276).")]
    private static partial void LogStillUnhealthyOnConsole(ILogger logger, int seconds);

    [LoggerMessage(Level = LogLevel.Error, Message = "Restarting the Service Bus emulator '{Resource}' failed: {Message}")]
    private static partial void LogRestartFailed(ILogger logger, string resource, string? message);
}
