using CareBridge.BuildingBlocks.Security;
using CareBridge.BuildingBlocks.Testing.Auth;
using Coordination.Api.Tests.Infrastructure;

namespace Coordination.Api.Tests.Security;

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
[Collection(CoordinationApiTestGroup.Name)]
public sealed class AuthorizationMatrixTests(CoordinationAuthorizationFactory factory)
{
    /// <summary>
    /// Every endpoint of the context and the one permission it requires, reviewed against ADR-018 §4. Add a row with every
    /// new endpoint: the completeness test fails until you do. Which personas get through follows from RolePermissions.
    /// </summary>
    public static EndpointAuthorizationMatrix Matrix { get; } = new()
    {
        // Reading tasks and their counters needs coordination.read: coordinators, clinicians and the operations manager.
        // Creating a task and moving it through its lifecycle needs coordination.write: coordinators only. Assigning it
        // needs coordination.assign: coordinators and the operations manager. The auditor has none (ADR-018 §4).
        { "GET", "/api/v1/tasks", Permissions.Coordination.Read },
        { "GET", "/api/v1/tasks/{id:guid}", Permissions.Coordination.Read },
        { "GET", "/api/v1/tasks:summarize", Permissions.Coordination.Read },
        { "POST", "/api/v1/tasks", Permissions.Coordination.Write },
        { "POST", "/api/v1/tasks/{id:guid}:start", Permissions.Coordination.Write },
        { "POST", "/api/v1/tasks/{id:guid}:complete", Permissions.Coordination.Write },
        { "POST", "/api/v1/tasks/{id:guid}:defer", Permissions.Coordination.Write },
        { "POST", "/api/v1/tasks/{id:guid}:reopen", Permissions.Coordination.Write },
        { "POST", "/api/v1/tasks/{id:guid}:cancel", Permissions.Coordination.Write },
        { "POST", "/api/v1/tasks/{id:guid}:assign", Permissions.Coordination.Assign },

        // Appointments (#78): reading them needs coordination.read; proposing one and moving it through its lifecycle
        // needs coordination.write, so only coordinators book, complete, cancel or mark a no-show.
        { "GET", "/api/v1/appointments", Permissions.Coordination.Read },
        { "GET", "/api/v1/appointments/{id:guid}", Permissions.Coordination.Read },
        { "POST", "/api/v1/appointments", Permissions.Coordination.Write },
        { "POST", "/api/v1/appointments/{id:guid}:book", Permissions.Coordination.Write },
        { "POST", "/api/v1/appointments/{id:guid}:complete", Permissions.Coordination.Write },
        { "POST", "/api/v1/appointments/{id:guid}:cancel", Permissions.Coordination.Write },
        { "POST", "/api/v1/appointments/{id:guid}:markNoShow", Permissions.Coordination.Write },

        // The FHIR R4 export (#115, ADR-022): a task as a Task, and a case's tasks, under the REST read's permission.
        { "GET", "/fhir/r4/Task/{id}", Permissions.Coordination.Read },
        { "GET", "/fhir/r4/Task", Permissions.Coordination.Read },
    };

    public static TheoryData<string, string, string> PersonaCases => Matrix.PersonaCases();

    // The synthetic data generator (#99) is the one machine client this context trusts.
    public static TheoryData<string, string, string> MachineClientCases => Matrix.MachineClientCases(MachineClients.SyntheticData);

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
    [MemberData(nameof(MachineClientCases))]
    public async Task Endpoint_MachineClient_IsLetThroughOnlyWithThePermission(string method, string route, string machineClient)
    {
        using var client = factory.CreateMatrixClient();

        await client.AssertMachineClientAsync(Matrix.Get(method, route), MachineClients.ByKey(machineClient), CancellationToken);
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
