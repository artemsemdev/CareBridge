using CareBridge.BuildingBlocks.Security;
using CareBridge.BuildingBlocks.Testing.Auth;
using Insights.Api.Tests.Infrastructure;

namespace Insights.Api.Tests.Security;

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
[Collection(InsightsApiTestGroup.Name)]
public sealed class AuthorizationMatrixTests(InsightsAuthorizationFactory factory)
{
    /// <summary>
    /// Every endpoint of the context and the one permission it requires, reviewed against ADR-018 §4: insights.read, which
    /// Cora, Dr. Lee and Omar hold and Ava, the auditor, does not. Add a row with every new endpoint: the completeness test
    /// fails until you do. Which personas get through follows from RolePermissions.
    /// </summary>
    public static EndpointAuthorizationMatrix Matrix { get; } = new()
    {
        { "GET", "/api/v1/insights/dashboard", Permissions.Insights.Read },
        { "GET", "/api/v1/insights/cases/{caseId:guid}/timeline", Permissions.Insights.Read },
        { "GET", "/api/v1/insights/alert-stats", Permissions.Insights.Read },
        { "GET", "/api/v1/insights/task-sla", Permissions.Insights.Read },
        { "GET", "/api/v1/insights/workload", Permissions.Insights.Read },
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
