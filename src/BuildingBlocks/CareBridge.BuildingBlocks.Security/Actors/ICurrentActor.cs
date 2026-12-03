using System.Security.Claims;

namespace CareBridge.BuildingBlocks.Security;

/// <summary>
/// The person acting in the current request, taken only from the validated token (ADR-018 §3): audit records and domain
/// events record <see cref="Actor.Subject"/>; request bodies never carry an actor. Register it with
/// <see cref="SecurityHostingExtensions.AddCareBridgeSecurity{TBuilder}"/> and inject it where the actor is recorded.
/// </summary>
public interface ICurrentActor
{
    /// <summary>
    /// Gets the actor, or <see langword="null"/> when no authenticated user is acting: outside an HTTP request (a message
    /// handler, a background job) or on an anonymous endpoint such as a health probe.
    /// </summary>
    Actor? Actor { get; }

    /// <summary>Gets the actor of an endpoint that requires a permission, where there always is one.</summary>
    /// <returns>The actor.</returns>
    /// <exception cref="InvalidOperationException">No authenticated user is acting.</exception>
    Actor GetRequiredActor() =>
        Actor ?? throw new InvalidOperationException(
            "No authenticated user is acting. Only endpoints that require a permission have an actor.");
}

/// <summary>An authenticated user or machine client, as the validated token describes them.</summary>
/// <param name="Subject">The stable identifier (<c>sub</c>), recorded in audit records and domain events.</param>
/// <param name="DisplayName">The display name (<c>name</c>), if the token carries one. Never use it as an identifier.</param>
/// <param name="Roles">The application roles (<c>roles</c>).</param>
public sealed record Actor(string Subject, string? DisplayName, IReadOnlyList<string> Roles)
{
    /// <summary>
    /// Gets the permissions the actor's roles grant: persona roles (<see cref="RolePermissions"/>) and, for a machine
    /// client, application roles (<see cref="ApplicationRolePermissions"/>).
    /// </summary>
    public IReadOnlyList<string> Permissions => [.. Security.Permissions.All.Where(HasPermission)];

    /// <summary>Returns whether the actor's roles grant <paramref name="permission"/>.</summary>
    /// <param name="permission">A permission from <see cref="Security.Permissions"/>.</param>
    /// <returns><see langword="true"/> if one of the roles grants it.</returns>
    public bool HasPermission(string permission) =>
        Roles.Any(role => RolePermissions.Grants(role, permission) || ApplicationRolePermissions.Grants(role, permission));

    /// <summary>
    /// Reads the actor from a principal that authentication has validated. Returns <see langword="null"/> for an
    /// anonymous principal or one without a <c>sub</c>.
    /// </summary>
    /// <param name="principal">The principal, usually <c>HttpContext.User</c>.</param>
    /// <returns>The actor, or <see langword="null"/>.</returns>
    public static Actor? FromPrincipal(ClaimsPrincipal? principal)
    {
        if (principal?.Identity?.IsAuthenticated != true
            || principal.FindFirst(CareBridgeClaimTypes.Subject)?.Value is not { Length: > 0 } subject)
        {
            return null;
        }

        return new Actor(
            subject,
            principal.FindFirst(CareBridgeClaimTypes.Name)?.Value,
            [.. principal.FindAll(CareBridgeClaimTypes.Roles).Select(claim => claim.Value)]);
    }
}
