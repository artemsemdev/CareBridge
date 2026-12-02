using CareBridge.BuildingBlocks.Security.Authorization;
using Microsoft.AspNetCore.Builder;

namespace CareBridge.BuildingBlocks.Security;

/// <summary>Declares the permission an endpoint requires (ADR-018 §3: every endpoint declares exactly one).</summary>
public static class PermissionEndpointConventionBuilderExtensions
{
    /// <summary>
    /// Requires <paramref name="permission"/> for the endpoint, or for every endpoint of a route group: only callers whose
    /// roles grant it (<see cref="RolePermissions"/>) get through; authenticated callers without it get <c>403</c>, and
    /// anonymous callers <c>401</c>. Declare it once per endpoint, either on the endpoint or on its group, not both.
    /// </summary>
    /// <example>
    /// <code>
    /// group.MapEndpoint&lt;OpenCaseEndpoint&gt;().RequirePermission(Permissions.Cases.Write);
    /// </code>
    /// </example>
    /// <typeparam name="TBuilder">The endpoint convention builder.</typeparam>
    /// <param name="builder">The endpoint or route group.</param>
    /// <param name="permission">A permission from <see cref="Permissions"/>.</param>
    /// <returns>The same builder.</returns>
    /// <exception cref="ArgumentException">The permission is not one of <see cref="Permissions.All"/>.</exception>
    public static TBuilder RequirePermission<TBuilder>(this TBuilder builder, string permission)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder.RequireAuthorization(new RequiredPermissionMetadata(permission));
    }
}
