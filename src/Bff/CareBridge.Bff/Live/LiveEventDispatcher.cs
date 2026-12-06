using System.Diagnostics.Metrics;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;

namespace CareBridge.Bff.Live;

/// <summary>
/// Pushes an integration event to the live hub's groups (#81): <see cref="LiveEventRouter"/> decides who, the hub context
/// sends. The Service Bus listener calls it for every message; the tests call it directly. Each push is a span
/// (<see cref="LiveTracing"/>), a child of the listener's consumer span.
/// </summary>
/// <param name="hub">The live hub's context.</param>
/// <param name="meterFactory">The meter factory, for the push counter.</param>
/// <param name="logger">The logger.</param>
public sealed partial class LiveEventDispatcher(IHubContext<LiveHub> hub, IMeterFactory meterFactory, ILogger<LiveEventDispatcher> logger)
{
    /// <summary>The meter of the live updates.</summary>
    public const string MeterName = "CareBridge.Bff.Live";

    private readonly Counter<long> _pushes = meterFactory.Create(MeterName).CreateCounter<long>(
        "carebridge.bff.live.pushes",
        unit: "{push}",
        description: "Pushes sent to the live hub's groups, by client method.");

    /// <summary>Routes an event and sends its pushes.</summary>
    /// <param name="topic">The event's topic (<see cref="LiveEventTopics"/>).</param>
    /// <param name="body">The event's body.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The number of pushes sent.</returns>
    /// <exception cref="System.Text.Json.JsonException">The body is malformed.</exception>
    public async Task<int> DispatchAsync(string topic, BinaryData body, CancellationToken cancellationToken)
    {
        var pushes = LiveEventRouter.Route(topic, body);
        foreach (var push in pushes)
        {
            using var activity = LiveTracing.StartPush(push);
            try
            {
                await hub.Clients.Groups(push.Groups).SendAsync(push.Method, push.Payload, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                LiveTracing.RecordFailure(activity, exception);
                throw;
            }

            _pushes.Add(1, new KeyValuePair<string, object?>(LiveTracing.MethodTag, push.Method));
        }

        LogDispatched(logger, topic, pushes.Count);
        return pushes.Count;
    }

    [LoggerMessage(EventId = 60, Level = LogLevel.Debug, Message = "Live update for {Topic}: {Pushes} push(es).")]
    private static partial void LogDispatched(ILogger logger, string topic, int pushes);
}
