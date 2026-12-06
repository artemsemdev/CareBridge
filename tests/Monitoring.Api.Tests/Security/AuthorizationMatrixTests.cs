using CareBridge.BuildingBlocks.Security;
using CareBridge.BuildingBlocks.Testing.Auth;
using Monitoring.Api.Tests.Infrastructure;

namespace Monitoring.Api.Tests.Security;

/// <summary>
/// The context's authorization matrix (ADR-018 §5), against the real API with real tokens and no Docker:
/// <list type="bullet">
///   <item>completeness: every endpoint is in <see cref="Matrix"/> with the permission it declares, and only the health
///   probes are anonymous;</item>
///   <item>every endpoint × persona: a persona whose role grants the permission is let through, every other gets 403;</item>
///   <item>every endpoint × machine client (#73): the device simulator, which the API trusts besides the BFF, is let
///   through where its application role grants the permission (recording readings) and gets 403 elsewhere;</item>
///   <item>an anonymous caller gets 401 on every endpoint;</item>
///   <item>a token that is wrong in any of the ways the services must refuse gets 401.</item>
/// </list>
/// </summary>
[Collection(MonitoringApiTestGroup.Name)]
public sealed class AuthorizationMatrixTests(MonitoringAuthorizationFactory factory)
{
    /// <summary>
    /// Every endpoint of the context and the one permission it requires, reviewed against ADR-018 §4. Add a row with every
    /// new endpoint: the completeness test fails until you do. Which personas get through follows from RolePermissions.
    /// </summary>
    public static EndpointAuthorizationMatrix Matrix { get; } = new()
    {
        // Recording a reading, one or a batch, needs observations.record; reading them observations.read. Coordinators
        // and clinicians have both; the operations manager and the auditor have neither (ADR-018 §4).
        { "POST", "/api/v1/observations", Permissions.Observations.Record },
        { "POST", "/api/v1/observations:batch", Permissions.Observations.Record },
        { "GET", "/api/v1/observations/{id:guid}", Permissions.Observations.Read },
        { "GET", "/api/v1/cases/{caseId:guid}/observations", Permissions.Observations.Read },
        { "GET", "/api/v1/observation-types", Permissions.Observations.Read },

        // Reading alerts and their counters needs alerts.read: coordinators, clinicians and the operations manager.
        // Triage (acknowledge, resolve, the batch) needs alerts.triage: coordinators and clinicians only. The auditor has
        // neither (ADR-018 §4).
        { "GET", "/api/v1/alerts", Permissions.Alerts.Read },
        { "GET", "/api/v1/alerts/{id:guid}", Permissions.Alerts.Read },
        { "GET", "/api/v1/alerts:summarize", Permissions.Alerts.Read },
        { "POST", "/api/v1/alerts/{id:guid}:acknowledge", Permissions.Alerts.Triage },
        { "POST", "/api/v1/alerts/{id:guid}:resolve", Permissions.Alerts.Triage },
        { "POST", "/api/v1/alerts:batchAcknowledge", Permissions.Alerts.Triage },

        // The FHIR R4 export (#115, ADR-022): a reading as an Observation, and a case's readings, under the REST read's
        // permission.
        { "GET", "/fhir/r4/Observation/{id}", Permissions.Observations.Read },
        { "GET", "/fhir/r4/Observation", Permissions.Observations.Read },
    };

    public static TheoryData<string, string, string> PersonaCases => Matrix.PersonaCases();

    public static TheoryData<string, string, string> MachineClientCases => Matrix.MachineClientCases(MachineClients.DeviceSimulator, MachineClients.SyntheticData);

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
