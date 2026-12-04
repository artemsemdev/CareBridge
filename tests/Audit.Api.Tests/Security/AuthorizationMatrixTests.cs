using Audit.Api.Tests.Infrastructure;
using CareBridge.BuildingBlocks.Security;
using CareBridge.BuildingBlocks.Testing.Auth;

namespace Audit.Api.Tests.Security;

/// <summary>
/// The context's authorization matrix (ADR-018 §5), against the real API with real tokens and no Docker:
/// <list type="bullet">
///   <item>completeness: every endpoint is in <see cref="Matrix"/> with the permission it declares, and only the health
///   probes are anonymous;</item>
///   <item>every endpoint × persona: a persona whose role grants the permission is let through, every other gets 403;</item>
///   <item>an anonymous caller gets 401 on every endpoint;</item>
///   <item>a token that is wrong in any of the ways the services must refuse gets 401.</item>
/// </list>
/// </summary>
[Collection(AuditApiTestGroup.Name)]
public sealed class AuthorizationMatrixTests(AuditAuthorizationFactory factory)
{
    /// <summary>
    /// Every endpoint of the context and the one permission it requires, reviewed against ADR-018 §4. Add a row with every
    /// new endpoint: the completeness test fails until you do. Which personas get through follows from RolePermissions.
    /// </summary>
    public static EndpointAuthorizationMatrix Matrix { get; } = new()
    {
        // audit.read: Omar (OpsManager) and Ava (Auditor). audit.verify and audit.export: Ava only.
        { "GET", "/api/v1/audit-records", Permissions.Audit.Read },
        { "GET", "/api/v1/audit-records/{id:guid}", Permissions.Audit.Read },
        { "GET", "/api/v1/audit-records:verify", Permissions.Audit.Verify },
        { "GET", "/api/v1/audit-records:export", Permissions.Audit.Export },
    };

    public static TheoryData<string, string, string> PersonaCases => Matrix.PersonaCases();

    public static TheoryData<string, string> EndpointCases => Matrix.EndpointCases();

    public static TheoryData<InvalidTokenKind> InvalidTokenCases => InvalidTokens.AllKinds;

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Endpoints_AllHaveExactlyTheirMatrixPermission_AndOnlyHealthProbesAreAnonymous()
    {
        using var client = factory.CreateClient(); // starts the host

        await EndpointAuthorizationAudit.AssertCompleteAsync(factory.Services, Matrix);
    }

    [Theory]
    [MemberData(nameof(PersonaCases))]
    public async Task Endpoint_Persona_IsLetThroughOnlyWithThePermission(string method, string route, string persona)
    {
        using var client = factory.CreateMatrixClient();

        await client.AssertPersonaAsync(Matrix.Get(method, route), Personas.ByKey(persona), CancellationToken);
    }

    [Theory]
    [MemberData(nameof(EndpointCases))]
    public async Task Endpoint_Anonymous_Returns401(string method, string route)
    {
        using var client = factory.CreateMatrixClient();

        await client.AssertAnonymousIsChallengedAsync(Matrix.Get(method, route), CancellationToken);
    }

    [Theory]
    [MemberData(nameof(InvalidTokenCases))]
    public async Task Endpoint_InvalidToken_Returns401(InvalidTokenKind kind)
    {
        using var client = factory.CreateMatrixClient();

        await client.AssertTokenIsRejectedAsync(Matrix.Endpoints[0], kind, CancellationToken);
    }
}
