namespace CareBridge.BuildingBlocks.Security;

/// <summary>
/// The JWT claims the services read (ADR-018 §2): <c>sub</c>, <c>name</c>, <c>roles</c> and <c>aud</c>, plus <c>azp</c>.
/// Inbound claims are not mapped to the long <c>ClaimTypes</c> URIs, so these are also the claim types on the principal.
/// </summary>
public static class CareBridgeClaimTypes
{
    /// <summary>
    /// The subject: the stable identifier of the actor, recorded in audit records and domain events. It is the actor's
    /// identifier; it is not mapped to <c>ClaimTypes.NameIdentifier</c>.
    /// </summary>
    public const string Subject = "sub";

    /// <summary>The display name. Also the principal's name claim type (<c>Identity.Name</c>).</summary>
    public const string Name = "name";

    /// <summary>The application roles. Also the principal's role claim type (<c>IsInRole</c>).</summary>
    public const string Roles = "roles";

    /// <summary>The audience: one per context, for example <c>carebridge-care-management</c>.</summary>
    public const string Audience = "aud";

    /// <summary>
    /// The authorized party: the client the token was issued to, which must be the BFF or a machine client the service
    /// trusts (<c>CareBridgeSecurityOptions.MachineClients</c>).
    /// </summary>
    public const string AuthorizedParty = "azp";
}
