using System.Text;
using CareBridge.BuildingBlocks.Security;
using CareBridge.BuildingBlocks.Security.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace CareBridge.BuildingBlocks.Testing.Auth;

/// <summary>
/// The completeness check of ADR-018 §5. It enumerates the service's <see cref="EndpointDataSource"/> and fails when an
/// endpoint allows anonymous access outside <see cref="AnonymousAllowList"/>, declares no permission (or more than one, or
/// authorization other than a permission), has no entry in the context's <see cref="EndpointAuthorizationMatrix"/>, or
/// requires a different permission than its entry. It also checks that the fallback policy denies anonymous callers and
/// that every permission policy grants exactly the roles of <see cref="RolePermissions"/> and
/// <see cref="ApplicationRolePermissions"/> (<see cref="PermissionPolicies.RolesGranting"/>).
/// </summary>
public static class EndpointAuthorizationAudit
{
    /// <summary>
    /// Gets the route templates that may allow anonymous access in a service: the health probes that ServiceDefaults maps
    /// (<c>MapDefaultEndpoints</c>), which the AppHost and Azure Container Apps call without a token. ADR-018 §3 names the
    /// probes generically (<c>/healthz</c>, <c>/ready</c>, <c>/startup</c>); these are CareBridge's.
    /// </summary>
    public static IReadOnlyList<string> AnonymousAllowList { get; } = ["/health/live", "/health/ready"];

    /// <summary>Lists the service's route endpoints and their authorization metadata, one entry per HTTP method.</summary>
    /// <param name="services">The service provider of the started host, for example <c>WebApplicationFactory.Services</c>.</param>
    /// <returns>The endpoints, ordered by route and method.</returns>
    public static IReadOnlyList<DiscoveredEndpoint> Discover(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);

        var endpoints = services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>();
        var discovered =
            from endpoint in endpoints
            let methods = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods is { Count: > 0 } httpMethods
                ? httpMethods
                : ["*"]
            from method in methods
            select Describe(endpoint, method.ToUpperInvariant());

        return [.. discovered
            .OrderBy(endpoint => endpoint.Route, StringComparer.OrdinalIgnoreCase)
            .ThenBy(endpoint => endpoint.Method, StringComparer.Ordinal)];
    }

    /// <summary>Finds every way in which the service breaks the rules above.</summary>
    /// <param name="services">The service provider of the started host.</param>
    /// <param name="matrix">The context's authorization matrix.</param>
    /// <param name="anonymousAllowList">The route templates that may be anonymous; defaults to <see cref="AnonymousAllowList"/>.</param>
    /// <returns>One message per problem; empty when the service is complete.</returns>
    public static async Task<IReadOnlyList<string>> FindProblemsAsync(
        IServiceProvider services,
        EndpointAuthorizationMatrix matrix,
        IEnumerable<string>? anonymousAllowList = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(matrix);

        var allowList = (anonymousAllowList ?? AnonymousAllowList).Select(RouteTemplates.Normalize).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var endpoints = Discover(services);
        var problems = new List<string>();

        foreach (var endpoint in endpoints)
        {
            problems.AddRange(CheckEndpoint(endpoint, matrix, allowList));
        }

        foreach (var entry in matrix.Where(entry => !endpoints.Any(endpoint => entry.Matches(endpoint.Method, endpoint.Route))))
        {
            problems.Add($"The matrix has {entry.Method} {entry.Route}, but the service maps no such endpoint. Remove or update the entry.");
        }

        foreach (var path in allowList)
        {
            if (endpoints.FirstOrDefault(endpoint => RouteMatches(endpoint.Route, path)) is { AllowsAnonymous: false } probe)
            {
                problems.Add($"{probe.Method} {probe.Route} is a health probe but requires authentication; probes must be anonymous (AllowAnonymous).");
            }
        }

        problems.AddRange(await CheckPoliciesAsync(services, endpoints));
        return problems;
    }

    /// <summary>Fails with every problem <see cref="FindProblemsAsync"/> finds.</summary>
    /// <param name="services">The service provider of the started host.</param>
    /// <param name="matrix">The context's authorization matrix.</param>
    /// <param name="anonymousAllowList">The route templates that may be anonymous; defaults to <see cref="AnonymousAllowList"/>.</param>
    /// <returns>A task that completes when the check has passed.</returns>
    /// <exception cref="AuthorizationMatrixException">The service breaks at least one rule.</exception>
    public static async Task AssertCompleteAsync(
        IServiceProvider services,
        EndpointAuthorizationMatrix matrix,
        IEnumerable<string>? anonymousAllowList = null)
    {
        var problems = await FindProblemsAsync(services, matrix, anonymousAllowList);
        if (problems.Count == 0)
        {
            return;
        }

        var message = new StringBuilder()
            .AppendLine($"The service's endpoints do not match its authorization matrix (ADR-018 §3, §5). {problems.Count} problem(s):");
        foreach (var problem in problems)
        {
            message.Append("  - ").AppendLine(problem);
        }

        message.Append("See docs/developer/security.md.");
        throw new AuthorizationMatrixException(message.ToString());
    }

    private static DiscoveredEndpoint Describe(RouteEndpoint endpoint, string method)
    {
        var metadata = endpoint.Metadata;
        var permissions = metadata.GetOrderedMetadata<RequiredPermissionMetadata>().Select(required => required.Permission).ToList();

        var other = metadata.GetOrderedMetadata<IAuthorizeData>()
            .Where(data => data is not RequiredPermissionMetadata)
            .Select(data => $"authorization data (policy '{data.Policy}', roles '{data.Roles}', schemes '{data.AuthenticationSchemes}')")
            .Concat(metadata.GetOrderedMetadata<AuthorizationPolicy>().Select(_ => "an inline authorization policy"))
            .Concat(metadata.GetOrderedMetadata<IAuthorizationRequirementData>().Select(_ => "inline authorization requirements"))
            .ToList();

        return new DiscoveredEndpoint(
            method,
            RouteTemplates.Normalize(endpoint.RoutePattern.RawText ?? string.Empty),
            permissions,
            metadata.GetMetadata<IAllowAnonymous>() is not null,
            other,
            endpoint.DisplayName ?? string.Empty);
    }

    private static IEnumerable<string> CheckEndpoint(DiscoveredEndpoint endpoint, EndpointAuthorizationMatrix matrix, HashSet<string> allowList)
    {
        var name = $"{endpoint.Method} {endpoint.Route}";

        if (endpoint.AllowsAnonymous)
        {
            if (!allowList.Any(path => RouteMatches(endpoint.Route, path)))
            {
                yield return $"{name} allows anonymous access. Only {string.Join(", ", allowList)} may (ADR-018 §3): remove AllowAnonymous.";
            }

            yield break;
        }

        if (endpoint.OtherAuthorization.Count > 0)
        {
            yield return $"{name} uses {string.Join(" and ", endpoint.OtherAuthorization)}. Declare a permission with RequirePermission(Permissions...) instead.";
        }

        switch (endpoint.Permissions.Count)
        {
            case 0:
                yield return $"{name} declares no permission. Add .RequirePermission(Permissions.<Area>.<Action>) to the endpoint (ADR-018 §3).";
                break;
            case > 1:
                yield return $"{name} declares {endpoint.Permissions.Count} permissions ({string.Join(", ", endpoint.Permissions)}). "
                    + "Declare exactly one, on the endpoint or on its group, not both.";
                break;
        }

        var entry = matrix.FirstOrDefault(candidate => candidate.Matches(endpoint.Method, endpoint.Route));
        if (entry is null)
        {
            var permission = endpoint.Permissions.Count == 1 ? endpoint.Permissions[0] : "<permission>";
            yield return $"{name} has no entry in the authorization matrix. Add {{ \"{endpoint.Method}\", \"{endpoint.Route}\", \"{permission}\" }} "
                + "to the context's EndpointAuthorizationMatrix after checking the permission against ADR-018 §4.";
        }
        else if (endpoint.Permissions.Count == 1 && endpoint.Permissions[0] != entry.Permission)
        {
            yield return $"{name} requires {endpoint.Permissions[0]}, but the authorization matrix says {entry.Permission}.";
        }
    }

    private static async Task<IEnumerable<string>> CheckPoliciesAsync(IServiceProvider services, IEnumerable<DiscoveredEndpoint> endpoints)
    {
        var problems = new List<string>();
        var policies = services.GetRequiredService<IAuthorizationPolicyProvider>();

        var fallback = await policies.GetFallbackPolicyAsync();
        if (fallback is null || !fallback.Requirements.OfType<DenyAnonymousAuthorizationRequirement>().Any())
        {
            problems.Add("The fallback policy does not require an authenticated user, so an endpoint without authorization data would be open. Call AddCareBridgeSecurity().");
        }

        foreach (var permission in endpoints.SelectMany(endpoint => endpoint.Permissions).Distinct(StringComparer.Ordinal))
        {
            var policy = await policies.GetPolicyAsync(permission);
            var expected = PermissionPolicies.RolesGranting(permission);
            var roles = policy?.Requirements.OfType<RolesAuthorizationRequirement>().SelectMany(requirement => requirement.AllowedRoles).ToList();

            if (policy is null)
            {
                problems.Add($"No authorization policy is named {permission}. Call AddCareBridgeSecurity().");
            }
            else if (!policy.Requirements.OfType<DenyAnonymousAuthorizationRequirement>().Any()
                || roles is null
                || !roles.Order(StringComparer.Ordinal).SequenceEqual(expected.Order(StringComparer.Ordinal)))
            {
                problems.Add($"The policy {permission} grants roles [{string.Join(", ", roles ?? [])}]; RolePermissions and ApplicationRolePermissions grant [{string.Join(", ", expected)}].");
            }
        }

        return problems;
    }

    private static bool RouteMatches(string route, string template) =>
        string.Equals(RouteTemplates.Normalize(route), RouteTemplates.Normalize(template), StringComparison.OrdinalIgnoreCase);
}

/// <summary>A route endpoint of the service under test and how it is authorized.</summary>
/// <param name="Method">The HTTP method in upper case, or <c>*</c> for any method.</param>
/// <param name="Route">The normalized route template.</param>
/// <param name="Permissions">The permissions it declares through <c>RequirePermission</c>.</param>
/// <param name="AllowsAnonymous">Whether it allows anonymous access.</param>
/// <param name="OtherAuthorization">Authorization metadata other than a permission, described.</param>
/// <param name="DisplayName">The endpoint's display name.</param>
public sealed record DiscoveredEndpoint(
    string Method,
    string Route,
    IReadOnlyList<string> Permissions,
    bool AllowsAnonymous,
    IReadOnlyList<string> OtherAuthorization,
    string DisplayName);

/// <summary>Thrown when a service breaks its authorization matrix.</summary>
public sealed class AuthorizationMatrixException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="AuthorizationMatrixException"/> class.</summary>
    public AuthorizationMatrixException()
    {
    }

    /// <summary>Initializes a new instance of the <see cref="AuthorizationMatrixException"/> class.</summary>
    /// <param name="message">What is wrong.</param>
    public AuthorizationMatrixException(string message)
        : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="AuthorizationMatrixException"/> class.</summary>
    /// <param name="message">What is wrong.</param>
    /// <param name="innerException">The cause.</param>
    public AuthorizationMatrixException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
