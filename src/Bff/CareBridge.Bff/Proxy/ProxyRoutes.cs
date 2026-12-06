using CareBridge.Bff.Configuration;
using CareBridge.Bff.Sessions;
using Yarp.ReverseProxy.Configuration;
using Yarp.ReverseProxy.Forwarder;

namespace CareBridge.Bff.Proxy;

/// <summary>
/// Builds the YARP route table from <see cref="BffOptions"/> by convention, so that a context added in M3 only
/// registers its name (and, if it differs from <c>carebridge-{name}</c>, its audience):
/// <list type="bullet">
/// <item><description>
/// <b>v2 contexts:</b> <c>/api/{name}/{**rest}</c> to <c>{address}/api/{rest}</c>, authenticated, with an access token
/// for the context's audience (<see cref="AccessTokenMiddleware"/>), the <c>Bff:Resilience:Timeout</c> and a circuit
/// breaker per context (<see cref="ContextCircuitBreakerMiddleware"/>). The response's relative <c>Location</c>
/// (<c>/api/v1/cases/42</c> after a <c>201</c>) is rewritten back to the browser's path,
/// <c>/api/{name}/v1/cases/42</c> (<see cref="ContextLocationTransform"/>).
/// </description></item>
/// <item><description>
/// <b>FHIR R4 facade (ADR-022, #114):</b> each path of <see cref="FhirRoutes"/>, <c>/fhir/r4/...</c>, to the context that
/// serves it, at the same path, authenticated with an access token for that context's audience and through its circuit
/// breaker, as its <c>/api</c> route.
/// </description></item>
/// <item><description>
/// <b>Dev server (Aspire run mode):</b> every other path to the SPA's Vite dev server, anonymous, WebSockets (HMR) included, and sessionless (<see cref="SessionlessEndpoints"/>): the
/// BFF does not read the session for them.
/// </description></item>
/// </list>
/// Every route drops the browser's <c>Cookie</c> header (the session cookie never leaves the BFF), the
/// <c>X-CSRF</c> header and any <c>Authorization</c> header the browser sent; API routes also drop <c>Set-Cookie</c>
/// from the responses. Other headers and bodies pass through unchanged (rewrite plan finding F13).
/// </summary>
internal static class ProxyRoutes
{
    /// <summary>The route metadata key that holds the audience of a context route.</summary>
    public const string AudienceMetadata = "CareBridge.Audience";

    /// <summary>The route metadata key that holds the context name of a context route (its circuit breaker, #92).</summary>
    public const string ContextMetadata = "CareBridge.Context";

    /// <summary>YARP's built-in policy name that requires an authenticated user (the default policy).</summary>
    private const string AuthenticatedPolicy = "default";

    /// <summary>YARP's built-in policy name for anonymous routes.</summary>
    private const string AnonymousPolicy = "anonymous";

    /// <summary>Returns the path prefix of a context's routes, <c>/api/{name}</c>.</summary>
    /// <param name="contextName">The context name in kebab case.</param>
    /// <returns>The prefix.</returns>
    public static string ContextPrefix(string contextName) => $"{BffPaths.Api}/{contextName.ToLowerInvariant()}";

    /// <summary>Returns the audience of a context: the configured one, or <c>carebridge-{name}</c>.</summary>
    /// <param name="contextName">The context name.</param>
    /// <param name="context">Its options.</param>
    /// <returns>The audience.</returns>
    public static string Audience(string contextName, BffContextOptions context) =>
        context.Audience ?? $"carebridge-{contextName.ToLowerInvariant()}";

    /// <summary>Builds the routes and clusters.</summary>
    /// <param name="options">The BFF options.</param>
    /// <returns>The route table.</returns>
    public static (IReadOnlyList<RouteConfig> Routes, IReadOnlyList<ClusterConfig> Clusters) Build(BffOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var routes = new List<RouteConfig>();
        var clusters = new List<ClusterConfig>();

        foreach (var (name, context) in options.Contexts.OrderBy(entry => entry.Key, StringComparer.Ordinal))
        {
            var contextName = name.ToLowerInvariant();
            var clusterId = $"context-{contextName}";
            routes.Add(new RouteConfig
            {
                RouteId = clusterId,
                ClusterId = clusterId,
                Match = new RouteMatch { Path = $"{ContextPrefix(contextName)}/{{**rest}}" },
                AuthorizationPolicy = AuthenticatedPolicy,
                Metadata = new Dictionary<string, string>
                {
                    [AudienceMetadata] = Audience(contextName, context),
                    [ContextMetadata] = contextName,
                },
                Transforms =
                [
                    .. ApiTransforms,
                    Transform("PathPattern", "/api/{**rest}"),
                    Transform(ContextLocationTransform.Key, ContextPrefix(contextName)),
                ],
            });
            clusters.Add(Cluster(clusterId, context.Address ?? $"https+http://{contextName}") with
            {
                // A context that sends nothing for this long gets 504 (ContextCircuitBreakerMiddleware writes the problem).
                HttpRequest = new ForwarderRequestConfig { ActivityTimeout = options.Resilience.Timeout },
            });
        }

        var contexts = options.Contexts.ToDictionary(
            entry => entry.Key.ToLowerInvariant(),
            entry => entry.Value,
            StringComparer.Ordinal);
        foreach (var fhir in FhirRoutes.All)
        {
            if (!contexts.TryGetValue(fhir.Context, out var context))
            {
                continue;
            }

            routes.Add(new RouteConfig
            {
                RouteId = FhirRoutes.RouteId(fhir),
                ClusterId = $"context-{fhir.Context}",
                Match = new RouteMatch { Path = FhirRoutes.PathTemplate(fhir) },
                AuthorizationPolicy = AuthenticatedPolicy,
                Metadata = new Dictionary<string, string>
                {
                    [AudienceMetadata] = Audience(fhir.Context, context),
                    [ContextMetadata] = fhir.Context,
                },

                // The path is forwarded as it is: the context maps the facade at /fhir/r4 too.
                Transforms = [.. ApiTransforms],
            });
        }

        if (options.Spa.DevServerAddress is { } devServer)
        {
            routes.Add(new RouteConfig
            {
                RouteId = "spa-dev-server",
                ClusterId = "spa-dev-server",
                // The catch-all has the lowest precedence, so /api, /bff, /fhir, /health and the callbacks win.
                Match = new RouteMatch { Path = "/{**rest}" },
                AuthorizationPolicy = AnonymousPolicy,
                Metadata = DevServerMetadata,
                Transforms = DevServerTransforms,
            });
            clusters.Add(Cluster("spa-dev-server", devServer));
        }

        return (routes, clusters);
    }

    private static IReadOnlyList<IReadOnlyDictionary<string, string>> ApiTransforms { get; } =
    [
        Transform("RequestHeaderRemove", "Cookie"),
        Transform("RequestHeaderRemove", BffPaths.CsrfHeader),
        new Dictionary<string, string> { ["ResponseHeaderRemove"] = "Set-Cookie", ["When"] = "Always" },
    ];

    private static Dictionary<string, string> DevServerMetadata => new() { [SessionlessEndpoints.RouteMetadata] = "true" };

    private static IReadOnlyList<IReadOnlyDictionary<string, string>> DevServerTransforms { get; } =
    [
        Transform("RequestHeaderRemove", "Cookie"),
    ];

    private static Dictionary<string, string> Transform(string name, string value) => new() { [name] = value };

    private static ClusterConfig Cluster(string id, string address) => new()
    {
        ClusterId = id,
        Destinations = new Dictionary<string, DestinationConfig>
        {
            ["primary"] = new() { Address = address },
        },
    };
}
