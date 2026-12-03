using System.Collections;
using CareBridge.BuildingBlocks.Security;
using Microsoft.AspNetCore.Routing.Patterns;

namespace CareBridge.BuildingBlocks.Testing.Auth;

/// <summary>
/// A context's authorization matrix as a test artifact (ADR-018 §5): every endpoint, by method and route template, with
/// the one permission it requires. Combined with <see cref="RolePermissions"/>, it says which personas each endpoint
/// lets through. It is the reviewed record of a context's API surface: <see cref="EndpointAuthorizationAudit"/> fails
/// when an endpoint has no entry or requires a different permission, and the matrix theory proves each entry over HTTP.
/// </summary>
/// <example>
/// <code>
/// public static EndpointAuthorizationMatrix Matrix { get; } = new()
/// {
///     { "POST", "/api/v1/cases", Permissions.Cases.Write },
///     { "GET", "/api/v1/cases/{id:guid}", Permissions.Cases.Read },
/// };
/// </code>
/// </example>
public sealed class EndpointAuthorizationMatrix : IEnumerable<MatrixEndpoint>
{
    private readonly List<MatrixEndpoint> _endpoints = [];

    /// <summary>Gets the endpoints, in the order they were added.</summary>
    public IReadOnlyList<MatrixEndpoint> Endpoints => _endpoints;

    /// <summary>Adds an endpoint.</summary>
    /// <param name="method">The HTTP method, for example <c>GET</c>.</param>
    /// <param name="route">The route template as mapped, for example <c>/api/v1/cases/{id:guid}</c>.</param>
    /// <param name="permission">The permission it requires, a constant from <see cref="Permissions"/>.</param>
    /// <exception cref="ArgumentException">The permission is unknown or the endpoint is already in the matrix.</exception>
    public void Add(string method, string route, string permission)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(method);
        ArgumentException.ThrowIfNullOrWhiteSpace(route);
        if (!Permissions.IsKnown(permission))
        {
            throw new ArgumentException($"Unknown permission '{permission}'. Use a constant from {nameof(Permissions)}.", nameof(permission));
        }

        var endpoint = new MatrixEndpoint(method.ToUpperInvariant(), RouteTemplates.Normalize(route), permission);
        if (_endpoints.Any(existing => existing.Matches(endpoint.Method, endpoint.Route)))
        {
            throw new ArgumentException($"{endpoint.Method} {endpoint.Route} is already in the matrix.", nameof(route));
        }

        _endpoints.Add(endpoint);
    }

    /// <summary>Finds an endpoint.</summary>
    /// <param name="method">The HTTP method.</param>
    /// <param name="route">The route template.</param>
    /// <returns>The endpoint.</returns>
    /// <exception cref="ArgumentException">The matrix has no such endpoint.</exception>
    public MatrixEndpoint Get(string method, string route) =>
        _endpoints.SingleOrDefault(endpoint => endpoint.Matches(method, route))
        ?? throw new ArgumentException($"{method} {route} is not in the matrix.", nameof(route));

    /// <summary>
    /// Gets one theory row per endpoint and persona: method, route and persona key. The rows are strings, so each is
    /// discovered and reported as its own test; the expected result follows from <see cref="RolePermissions"/>.
    /// </summary>
    /// <returns>The rows.</returns>
    public TheoryData<string, string, string> PersonaCases()
    {
        var rows = new TheoryData<string, string, string>();
        foreach (var endpoint in _endpoints)
        {
            foreach (var persona in Personas.All)
            {
                rows.Add(endpoint.Method, endpoint.Route, persona.Key);
            }
        }

        return rows;
    }

    /// <summary>
    /// Gets one theory row per endpoint and machine client the context trusts (#73): method, route and client key. The
    /// expected result follows from <see cref="ApplicationRolePermissions"/>.
    /// </summary>
    /// <param name="clients">The machine clients the context trusts, for example <see cref="MachineClients.DeviceSimulator"/>.</param>
    /// <returns>The rows.</returns>
    public TheoryData<string, string, string> MachineClientCases(params IReadOnlyList<MachineClient> clients)
    {
        ArgumentNullException.ThrowIfNull(clients);

        var rows = new TheoryData<string, string, string>();
        foreach (var endpoint in _endpoints)
        {
            foreach (var client in clients)
            {
                rows.Add(endpoint.Method, endpoint.Route, client.Key);
            }
        }

        return rows;
    }

    /// <summary>Gets one theory row per endpoint: method and route.</summary>
    /// <returns>The rows.</returns>
    public TheoryData<string, string> EndpointCases()
    {
        var rows = new TheoryData<string, string>();
        foreach (var endpoint in _endpoints)
        {
            rows.Add(endpoint.Method, endpoint.Route);
        }

        return rows;
    }

    /// <inheritdoc />
    public IEnumerator<MatrixEndpoint> GetEnumerator() => _endpoints.GetEnumerator();

    /// <inheritdoc />
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>One endpoint of an <see cref="EndpointAuthorizationMatrix"/>.</summary>
/// <param name="Method">The HTTP method in upper case, or <c>*</c> for an endpoint that accepts any method.</param>
/// <param name="Route">The normalized route template: leading slash, no trailing slash.</param>
/// <param name="Permission">The permission it requires.</param>
public sealed record MatrixEndpoint(string Method, string Route, string Permission)
{
    /// <summary>Returns whether the persona's role grants the endpoint's permission.</summary>
    /// <param name="persona">The persona.</param>
    /// <returns><see langword="true"/> if the persona must be let through.</returns>
    public bool Allows(Persona persona)
    {
        ArgumentNullException.ThrowIfNull(persona);
        return persona.IsGranted(Permission);
    }

    /// <summary>Returns whether the machine client's application role grants the endpoint's permission.</summary>
    /// <param name="client">The machine client.</param>
    /// <returns><see langword="true"/> if the client must be let through.</returns>
    public bool Allows(MachineClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        return client.IsGranted(Permission);
    }

    /// <summary>Returns whether this is the endpoint for a method and route template.</summary>
    /// <param name="method">The HTTP method.</param>
    /// <param name="route">The route template, normalized or not.</param>
    /// <returns><see langword="true"/> on a match (method and route are compared case-insensitively).</returns>
    public bool Matches(string method, string route) =>
        string.Equals(Method, method, StringComparison.OrdinalIgnoreCase)
        && string.Equals(Route, RouteTemplates.Normalize(route), StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc />
    public override string ToString() => $"{Method} {Route} ({Permission})";
}

/// <summary>Route template helpers for the authorization-matrix kit.</summary>
public static class RouteTemplates
{
    /// <summary>Normalizes a route template: a leading slash and no trailing slash, except for the root.</summary>
    /// <param name="route">The template, for example <c>/api/v1/cases/</c>.</param>
    /// <returns>The normalized template, for example <c>/api/v1/cases</c>.</returns>
    public static string Normalize(string route)
    {
        ArgumentNullException.ThrowIfNull(route);

        return "/" + route.Trim().Trim('/');
    }

    /// <summary>
    /// Builds a request path that the route template matches: literals as they are, and a sample value per parameter that
    /// satisfies its constraint (a new GUID for <c>guid</c>, <c>1</c> for numbers, and so on).
    /// </summary>
    /// <param name="route">The route template.</param>
    /// <returns>The path.</returns>
    public static string SamplePath(string route)
    {
        var pattern = RoutePatternFactory.Parse(Normalize(route));
        var segments = pattern.PathSegments.Select(segment => string.Concat(segment.Parts.Select(SampleText)));
        return "/" + string.Join('/', segments);
    }

    private static string SampleText(RoutePatternPart part) => part switch
    {
        RoutePatternLiteralPart literal => literal.Content,
        RoutePatternSeparatorPart separator => separator.Content,
        RoutePatternParameterPart parameter => SampleValue(parameter),
        _ => string.Empty,
    };

    private static string SampleValue(RoutePatternParameterPart parameter)
    {
        // The constraint names without their arguments, for example "range" for "range(1,10)".
        var constraints = parameter.ParameterPolicies
            .Select(policy => (policy.Content ?? string.Empty).Split('(')[0])
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return constraints.Contains("guid") ? Guid.NewGuid().ToString()
            : constraints.Overlaps(["int", "long", "decimal", "double", "float", "min", "max", "range"]) ? "1"
            : constraints.Contains("bool") ? "true"
            : constraints.Contains("datetime") ? "2026-01-01"
            : "sample";
    }
}
