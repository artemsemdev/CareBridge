using System.Security.Claims;

namespace ArchFixture.Beta.Api;

/// <summary>VIOLATION (no mock authentication): builds an authenticated principal itself instead of taking it from the token.</summary>
public static class BetaImpersonation
{
    public static ClaimsPrincipal ActAsAdmin() =>
        new(new ClaimsIdentity([new Claim("sub", "admin"), new Claim("roles", "OpsManager")], authenticationType: "Fake"));
}
