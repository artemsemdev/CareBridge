using Microsoft.Net.Http.Headers;
using Yarp.ReverseProxy.Transforms;
using Yarp.ReverseProxy.Transforms.Builder;

namespace CareBridge.Bff.Proxy;

/// <summary>
/// The response transform of the v2 context routes that undoes their path rewrite for the <c>Location</c> header. A
/// context serves <c>/api/v1/cases</c>, and the browser sees it as <c>/api/{context}/v1/cases</c> (ADR-018), so a
/// <c>201 Created</c> with <c>Location: /api/v1/cases/42</c> would point the browser at a path the BFF does not route.
/// The transform rewrites a relative <c>Location</c> that starts with <c>/api/</c> to the route's prefix:
/// <c>/api/care-management/v1/cases/42</c>. Absolute URLs, other paths and a <c>Location</c> that already carries the
/// prefix pass unchanged.
/// </summary>
/// <remarks>
/// Used in the route table as <c>{ "ContextLocationPrefix": "/api/care-management" }</c> (<see cref="ProxyRoutes"/>);
/// registered with <c>AddTransformFactory&lt;ContextLocationTransform&gt;()</c>.
/// </remarks>
internal sealed class ContextLocationTransform : ITransformFactory
{
    /// <summary>The transform's key in a route's transforms; its value is the context's prefix.</summary>
    public const string Key = "ContextLocationPrefix";

    private const string ServiceApiPrefix = "/api/";

    /// <summary>Rewrites a service's relative <c>Location</c> to the BFF's path for it.</summary>
    /// <param name="location">The <c>Location</c> the service sent.</param>
    /// <param name="contextPrefix">The route's prefix, for example <c>/api/care-management</c>.</param>
    /// <returns>The rewritten location, or <paramref name="location"/> when it is not a relative <c>/api/</c> path.</returns>
    public static string Rewrite(string location, string contextPrefix)
    {
        ArgumentNullException.ThrowIfNull(location);
        ArgumentNullException.ThrowIfNull(contextPrefix);

        var prefix = contextPrefix.TrimEnd('/');
        var isServicePath = location.StartsWith(ServiceApiPrefix, StringComparison.Ordinal);
        var isAlreadyRewritten = location.StartsWith($"{prefix}/", StringComparison.Ordinal);
        return isServicePath && !isAlreadyRewritten
            ? $"{prefix}/{location[ServiceApiPrefix.Length..]}"
            : location;
    }

    /// <inheritdoc />
    public bool Validate(TransformRouteValidationContext context, IReadOnlyDictionary<string, string> transformValues)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(transformValues);

        if (!transformValues.TryGetValue(Key, out var prefix))
        {
            return false;
        }

        if (transformValues.Count != 1 || !IsValidPrefix(prefix))
        {
            context.Errors.Add(new ArgumentException(
                $"The {Key} transform takes one value, a path prefix such as /api/care-management; got '{prefix}'."));
        }

        return true;
    }

    /// <inheritdoc />
    public bool Build(TransformBuilderContext context, IReadOnlyDictionary<string, string> transformValues)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(transformValues);

        if (!transformValues.TryGetValue(Key, out var prefix))
        {
            return false;
        }

        if (!IsValidPrefix(prefix))
        {
            throw new ArgumentException($"The {Key} transform needs a path prefix such as /api/care-management; got '{prefix}'.", nameof(transformValues));
        }

        context.AddResponseTransform(responseContext =>
        {
            var headers = responseContext.HttpContext.Response.Headers;
            if (headers.TryGetValue(HeaderNames.Location, out var values) && values.Count == 1 && values[0] is { } location)
            {
                headers.Location = Rewrite(location, prefix);
            }

            return ValueTask.CompletedTask;
        });
        return true;
    }

    private static bool IsValidPrefix(string prefix) =>
        prefix.StartsWith('/') && !prefix.StartsWith("//", StringComparison.Ordinal) && prefix.Length > 1;
}
