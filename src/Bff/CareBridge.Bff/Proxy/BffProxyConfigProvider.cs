using CareBridge.Bff.Configuration;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using Yarp.ReverseProxy.Configuration;

namespace CareBridge.Bff.Proxy;

/// <summary>
/// Gives YARP the route table that <see cref="ProxyRoutes"/> builds from the validated <see cref="BffOptions"/>. The
/// table is fixed for the life of the process: a new context or a cutover is a configuration change and a restart.
/// </summary>
internal sealed class BffProxyConfigProvider(IOptions<BffOptions> options) : IProxyConfigProvider
{
    private readonly Lazy<IProxyConfig> _config = new(() =>
    {
        var (routes, clusters) = ProxyRoutes.Build(options.Value);
        return new StaticProxyConfig(routes, clusters);
    });

    public IProxyConfig GetConfig() => _config.Value;

    private sealed class StaticProxyConfig(IReadOnlyList<RouteConfig> routes, IReadOnlyList<ClusterConfig> clusters) : IProxyConfig
    {
        public IReadOnlyList<RouteConfig> Routes { get; } = routes;

        public IReadOnlyList<ClusterConfig> Clusters { get; } = clusters;

        public IChangeToken ChangeToken { get; } = new CancellationChangeToken(CancellationToken.None);
    }
}
