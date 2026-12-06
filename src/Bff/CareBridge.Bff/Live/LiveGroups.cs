using System.Security.Claims;
using CareBridge.BuildingBlocks.Security;

namespace CareBridge.Bff.Live;

/// <summary>
/// The SignalR groups of the live hub (#81). Every connection joins the groups of its signed-in user when it connects:
/// <list type="bullet">
/// <item><description><c>user:&lt;sub&gt;</c>, the user's own pushes by subject (a notification's recipient key).</description></item>
/// <item><description>
/// <c>user-id:&lt;id&gt;</c>, the same user by the id that integration events carry for a user (a task's assignee),
/// <see cref="SubjectUserIds.FromSubject"/> of the subject. That id is one-way, so the hub computes it at connect time
/// instead of inverting it when an event arrives.
/// </description></item>
/// <item><description><c>role:&lt;Role&gt;</c>, one per application role the session holds (<see cref="Roles.All"/> only).</description></item>
/// </list>
/// Who receives an event is decided by permission, through <see cref="RolePermissions.RolesWith"/>, never by a list of
/// roles here.
/// </summary>
public static class LiveGroups
{
    /// <summary>The group of one user, by subject.</summary>
    /// <param name="subject">The <c>sub</c> claim.</param>
    /// <returns>The group name.</returns>
    public static string User(string subject)
    {
        ArgumentException.ThrowIfNullOrEmpty(subject);
        return $"user:{subject}";
    }

    /// <summary>The group of one user, by the user id that integration events carry.</summary>
    /// <param name="userId">The id, <see cref="SubjectUserIds.FromSubject"/> of the subject.</param>
    /// <returns>The group name.</returns>
    public static string UserId(Guid userId) => $"user-id:{userId:D}";

    /// <summary>The group of one application role.</summary>
    /// <param name="role">The role, as in the <c>roles</c> claim.</param>
    /// <returns>The group name.</returns>
    public static string Role(string role)
    {
        ArgumentException.ThrowIfNullOrEmpty(role);
        return $"role:{role}";
    }

    /// <summary>
    /// A group as a span may name it (#301): a role group as it is, a user's group only by its kind, <c>user</c> or
    /// <c>user-id</c>, never the subject or the id.
    /// </summary>
    /// <param name="group">A group name from this class.</param>
    /// <returns>The group without its user; <c>other</c> for a name this class does not make.</returns>
    public static string Audience(string group)
    {
        ArgumentException.ThrowIfNullOrEmpty(group);

        if (group.StartsWith("role:", StringComparison.Ordinal))
        {
            return group;
        }

        if (group.StartsWith("user-id:", StringComparison.Ordinal))
        {
            return "user-id";
        }

        return group.StartsWith("user:", StringComparison.Ordinal) ? "user" : "other";
    }

    /// <summary>The role groups of every role that grants <paramref name="permission"/>.</summary>
    /// <param name="permission">A permission from <see cref="Permissions"/>.</param>
    /// <returns>The groups, in the order of <see cref="Roles.All"/>.</returns>
    public static IReadOnlyList<string> WithPermission(string permission) =>
        [.. RolePermissions.RolesWith(permission).Select(Role)];

    /// <summary>The groups a signed-in user's connection joins.</summary>
    /// <param name="user">The session's principal.</param>
    /// <returns>The groups; empty for an anonymous principal or one without a subject.</returns>
    public static IReadOnlyList<string> For(ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);

        var subject = user.FindFirst(BffClaimTypes.Subject)?.Value;
        if (user.Identity?.IsAuthenticated != true || string.IsNullOrEmpty(subject))
        {
            return [];
        }

        var roles = user.FindAll(BffClaimTypes.Roles)
            .Select(claim => claim.Value)
            .Where(role => Roles.All.Contains(role, StringComparer.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .Select(Role);
        return [User(subject), UserId(SubjectUserIds.FromSubject(subject)), .. roles];
    }
}
