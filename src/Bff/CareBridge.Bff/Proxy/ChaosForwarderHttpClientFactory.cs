using CareBridge.ServiceDefaults.Chaos;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;
using Polly;
using Yarp.ReverseProxy.Forwarder;

namespace CareBridge.Bff.Proxy;

/// <summary>
/// YARP's HTTP client for the context routes with the chaos strategies of <see cref="CareBridgeChaosOptions"/> as its
/// innermost handler (#92). YARP does not use <c>IHttpClientFactory</c>, so the chaos handler that ServiceDefaults puts on
/// every other client never sees a proxied call; this factory adds it. It is registered only when chaos is on
/// (<see cref="CareBridgeChaos.IsActive"/>: Testing or Development, and <c>Chaos:Enabled=true</c>), and it leaves the
/// SPA dev server route alone.
/// </summary>
/// <param name="chaos">The chaos options.</param>
/// <param name="logger">YARP's logger.</param>
internal sealed class ChaosForwarderHttpClientFactory(
    IOptionsMonitor<CareBridgeChaosOptions> chaos,
    ILogger<ForwarderHttpClientFactory> logger) : ForwarderHttpClientFactory(logger)
{
    /// <summary>The cluster id prefix of the context routes (<see cref="ProxyRoutes"/>).</summary>
    private const string ContextClusterPrefix = "context-";

    protected override HttpMessageHandler WrapHandler(ForwarderHttpClientContext context, HttpMessageHandler handler)
    {
        ArgumentNullException.ThrowIfNull(context);

        var inner = base.WrapHandler(context, handler);
        if (!context.ClusterId.StartsWith(ContextClusterPrefix, StringComparison.Ordinal))
        {
            return inner;
        }

        var pipeline = new ResiliencePipelineBuilder<HttpResponseMessage>().AddCareBridgeChaos(chaos).Build();
#pragma warning disable CA2000 // YARP owns the handler chain and disposes it with the client.
        return new ResilienceHandler(pipeline) { InnerHandler = inner };
#pragma warning restore CA2000
    }
}
