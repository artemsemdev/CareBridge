using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CareBridge.Bff.Live;

/// <summary>The live updates (#81): the SignalR hub at <see cref="BffPaths.LiveHub"/> and the events that feed it.</summary>
internal static class LiveUpdatesExtensions
{
    /// <summary>The largest message a client may send. Clients send only the protocol's handshake and pings.</summary>
    public const long MaximumReceiveMessageSize = 4 * 1024;

    public static IServiceCollection AddBffLiveUpdates(this IServiceCollection services)
    {
        services.AddSignalR(options =>
        {
            options.EnableDetailedErrors = false;
            options.MaximumReceiveMessageSize = MaximumReceiveMessageSize;
        })
        .AddJsonProtocol(options =>
            // The SPA's payload schemas leave absent fields out rather than null.
            options.PayloadSerializerOptions.DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull);

        services.TryAddSingleton<BffServiceBus>();
        services.AddSingleton<LiveEventDispatcher>();
        services.AddHostedService<LiveEventListener>();
        return services;
    }

    public static IEndpointRouteBuilder MapBffLiveHub(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapHub<LiveHub>(BffPaths.LiveHub, options =>
            {
                // Server-sent events are off: a browser's EventSource cannot carry X-CSRF. WebSockets are checked by
                // Origin instead (CsrfHeaderMiddleware); long polling carries the header on every request.
                options.Transports = HttpTransportType.WebSockets | HttpTransportType.LongPolling;

                // The connection ends when the session's ticket expires (the idle timeout); the SPA reconnects, and the
                // negotiate request is authenticated again, so an ended session never keeps a connection open.
                options.CloseOnAuthenticationExpiration = true;
            })
            .RequireAuthorization();
        return endpoints;
    }
}
