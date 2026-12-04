using System.Security.Claims;
using CareBridge.BuildingBlocks.Security;

namespace CareBridge.Bff.AccessAudit;

/// <summary>
/// The purpose of use an access event records (#85), from the reader's roles: the code set of
/// <c>PatientRecordAccessed.PurposeCode</c>. The event carries the purpose, never the role.
/// </summary>
/// <remarks>
/// CareBridge has no break-the-glass or declared-purpose flow: what a user may read follows from their role (ADR-018 §4),
/// and so does why. The codes map to HL7 v3 PurposeOfUse: <see cref="Treatment"/> is <c>TREAT</c>,
/// <see cref="Operations"/> is <c>HOPERAT</c>. A user with a treatment role and another role reads for treatment.
/// </remarks>
internal static class AccessPurposes
{
    /// <summary>Care coordinators and clinicians: the patient's care (HL7 <c>TREAT</c>).</summary>
    public const string Treatment = "treatment";

    /// <summary>Operations managers: running the service (HL7 <c>HOPERAT</c>).</summary>
    public const string Operations = "operations";

    /// <summary>A reader with none of the roles above. The APIs grant case reads to no other role today.</summary>
    public const string Unspecified = "unspecified";

    /// <summary>Gets every purpose code.</summary>
    public static IReadOnlyList<string> All { get; } = [Treatment, Operations, Unspecified];

    /// <summary>Returns the purpose of a reader's access.</summary>
    /// <param name="user">The session's user.</param>
    /// <returns>The purpose code.</returns>
    public static string For(ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);

        if (user.HasClaim(BffClaimTypes.Roles, Roles.CareCoordinator) || user.HasClaim(BffClaimTypes.Roles, Roles.Clinician))
        {
            return Treatment;
        }

        return user.HasClaim(BffClaimTypes.Roles, Roles.OpsManager) ? Operations : Unspecified;
    }
}
