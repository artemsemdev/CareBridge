using Microsoft.AspNetCore.Authorization;

namespace CareBridge.BuildingBlocks.Security.Authorization;

/// <summary>
/// Endpoint metadata: the endpoint requires one permission, through the authorization policy of the same name. Added by
/// <see cref="PermissionEndpointConventionBuilderExtensions.RequirePermission{TBuilder}"/>. The authorization-matrix tests
/// read it from the endpoint data source to check that every endpoint declares exactly one permission.
/// </summary>
public sealed class RequiredPermissionMetadata : IAuthorizeData
{
    /// <summary>Initializes a new instance of the <see cref="RequiredPermissionMetadata"/> class.</summary>
    /// <param name="permission">A permission from <see cref="Permissions"/>.</param>
    /// <exception cref="ArgumentException">The permission is not one of <see cref="Permissions.All"/>.</exception>
    public RequiredPermissionMetadata(string permission)
    {
        if (!Permissions.IsKnown(permission))
        {
            throw new ArgumentException(
                $"Unknown permission '{permission}'. Use a constant from {typeof(Permissions).FullName} (ADR-018 §4).",
                nameof(permission));
        }

        Permission = permission;
    }

    /// <summary>Gets the permission.</summary>
    public string Permission { get; }

    /// <inheritdoc />
    /// <remarks>The policy is named after the permission.</remarks>
    public string? Policy
    {
        get => Permission;
        set => throw new NotSupportedException("The policy of a RequiredPermissionMetadata is its permission.");
    }

    /// <inheritdoc />
    /// <remarks>Always <see langword="null"/>: endpoints never check roles directly.</remarks>
    public string? Roles
    {
        get => null;
        set => throw new NotSupportedException("Endpoints require permissions, not roles (ADR-018 §3).");
    }

    /// <inheritdoc />
    /// <remarks>Always <see langword="null"/>: the default scheme, JwtBearer.</remarks>
    public string? AuthenticationSchemes
    {
        get => null;
        set => throw new NotSupportedException("Every endpoint uses the default JwtBearer scheme.");
    }

    /// <inheritdoc />
    public override string ToString() => $"RequiredPermissionMetadata({Permission})";
}
