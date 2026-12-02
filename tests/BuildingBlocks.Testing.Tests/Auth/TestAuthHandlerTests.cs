using System.Net;
using System.Net.Http.Json;
using CareBridge.BuildingBlocks.Testing.Auth;

namespace BuildingBlocks.Testing.Tests.Auth;

public sealed class TestAuthHandlerTests : IAsyncLifetime
{
    private AuthTestApp _app = null!;

    public static TheoryData<string> AllPersonas => Personas.AllKeysAsTheoryData;

    public async ValueTask InitializeAsync() =>
        _app = await AuthTestApp.StartAsync(services => services.AddTestAuthentication());

    public ValueTask DisposeAsync() => _app.DisposeAsync();

    [Fact]
    public async Task Get_WithoutPersona_Returns401()
    {
        using var response = await _app.Client.GetAsync(new Uri("/me", UriKind.Relative), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Get_UnknownPersona_Returns401()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/me");
        request.Headers.Add(TestAuthHandler.PersonaHeader, "mallory");

        using var response = await _app.Client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Get_AsCora_SeesCorasClaims()
    {
        _app.Client.ActAs(Personas.Cora);

        var me = await _app.Client.GetFromJsonAsync<Me>("/me", TestContext.Current.CancellationToken);

        me.ShouldNotBeNull();
        me.ShouldSatisfyAllConditions(
            () => me.Sub.ShouldBe("synthetic-persona-cora"),
            () => me.Name.ShouldBe("Cora"),
            () => me.Roles.ShouldBe([CareBridgeRoles.CareCoordinator]));
    }

    [Theory]
    [MemberData(nameof(AllPersonas))]
    public async Task GetAudit_Persona_FollowsTheAuditReadPermission(string personaKey)
    {
        var persona = Personas.ByKey(personaKey);
        var expected = persona.Role is CareBridgeRoles.OpsManager or CareBridgeRoles.Auditor
            ? HttpStatusCode.OK
            : HttpStatusCode.Forbidden;
        _app.Client.ActAs(persona);

        using var response = await _app.Client.GetAsync(new Uri("/audit", UriKind.Relative), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(expected);
    }
}
