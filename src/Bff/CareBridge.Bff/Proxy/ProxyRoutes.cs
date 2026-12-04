using CareBridge.Bff.Configuration;
using CareBridge.Bff.Sessions;
using Yarp.ReverseProxy.Configuration;

namespace CareBridge.Bff.Proxy;

/// <summary>
/// Builds the YARP route table from <see cref="BffOptions"/> by convention, so that a context added in M3 only
/// registers its name (and, if it differs from <c>carebridge-{name}</c>, its audience):
/// <list type="bullet">
/// <item><description>
/// <b>v2 contexts:</b> <c>/api/{name}/{**rest}</c> to <c>{address}/api/{rest}</c>, authenticated, with an access token
/// for the context's audience (<see cref="AccessTokenMiddleware"/>). The response's relative <c>Location</c>
/// (<c>/api/v1/cases/42</c> after a <c>201</c>) is rewritten back to the browser's path,
/// <c>/api/{name}/v1/cases/42</c> (<see cref="ContextLocationTransform"/>).
/// </description></item>
/// <item><description>
/// <b>Legacy API:</b> each prefix in <see cref="BffLegacyOptions.EffectiveApiPaths"/> (<c>{prefix}/{**rest}</c>, where a
/// prefix may hold a route parameter such as <c>{caseId}</c>) to the legacy gateway, unchanged and authenticated, but
/// with no token and no user identity: the legacy services have no authentication, and the BFF sends them nothing they
/// could mistake for one. Each cutover removes its prefixes.
/// </description></item>
/// <item><description>
/// <b>Dev servers (Aspire run mode):</b> <c>/legacy/{**rest}</c> to the legacy SPA and every other path to the v2 SPA's
/// Vite dev server, anonymous, WebSockets (HMR) included, and sessionless (<see cref="SessionlessEndpoints"/>): the
/// BFF does not read the session for them.
/// </description></item>
/// </list>
/// Every route drops the browser's <c>Cookie</c> header (the session cookie never leaves the BFF), the
/// <c>X-CSRF</c> header and any <c>Authorization</c> header the browser sent; API routes also drop <c>Set-Cookie</c>
/// from the responses. Other headers and bodies pass through unchanged (legacy finding F13).
/// </summary>
internal static class ProxyRoutes
{
    /// <summary>The route metadata key that holds the audience of a context route.</summary>
    public const string AudienceMetadata = "CareBridge.Audience";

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
                Metadata = new Dictionary<string, string> { [AudienceMetadata] = Audience(contextName, context) },
                Transforms =
                [
                    .. ApiTransforms,
                    Transform("PathPattern", "/api/{**rest}"),
                    Transform(ContextLocationTransform.Key, ContextPrefix(contextName)),
                ],
            });
            clusters.Add(Cluster(clusterId, context.Address ?? $"https+http://{contextName}"));
        }

        if (options.Legacy.GatewayAddress is { } gateway)
        {
            const string legacyCluster = "legacy-gateway";
            foreach (var path in options.Legacy.EffectiveApiPaths)
            {
                routes.Add(new RouteConfig
                {
                    RouteId = LegacyRouteId(path),
                    ClusterId = legacyCluster,
                    Match = new RouteMatch { Path = $"{path}/{{**rest}}" },
                    AuthorizationPolicy = AuthenticatedPolicy,
                    Transforms = ApiTransforms,
                });
            }

            clusters.Add(Cluster(legacyCluster, gateway));
        }

        if (options.Legacy.UiAddress is { } legacyUi)
        {
            routes.Add(new RouteConfig
            {
                RouteId = "legacy-ui",
                ClusterId = "legacy-ui",
                Match = new RouteMatch { Path = $"{BffPaths.LegacyUi}/{{**rest}}" },
                AuthorizationPolicy = AnonymousPolicy,
                Metadata = DevServerMetadata,
                Transforms = DevServerTransforms,
            });
            clusters.Add(Cluster("legacy-ui", legacyUi));
        }

        if (options.Spa.DevServerAddress is { } devServer)
        {
            routes.Add(new RouteConfig
            {
                RouteId = "spa-dev-server",
                ClusterId = "spa-dev-server",
                // The catch-all has the lowest precedence, so /api, /bff, /health and the callbacks win.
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

    /// <summary>Returns the route ID of a legacy path: <c>/api/cases/{caseId}/timeline</c> is <c>legacy-api-cases-caseId-timeline</c>.</summary>
    /// <param name="path">The legacy path prefix.</param>
    /// <returns>The route ID.</returns>
    public static string LegacyRouteId(string path) =>
        $"legacy{path.Replace('/', '-').Replace("{", string.Empty, StringComparison.Ordinal).Replace("}", string.Empty, StringComparison.Ordinal)}";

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
