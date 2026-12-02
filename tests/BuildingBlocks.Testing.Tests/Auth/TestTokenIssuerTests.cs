using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using CareBridge.BuildingBlocks.Security;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Time;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace BuildingBlocks.Testing.Tests.Auth;

public sealed class TestTokenIssuerTests : IAsyncLifetime
{
    private const string Audience = "carebridge-monitoring";

    private readonly FakeTimeProvider _clock = TestClock.Create();
    private readonly TestTokenIssuer _issuer;
    private AuthTestApp _app = null!;

    public TestTokenIssuerTests()
    {
        _issuer = new TestTokenIssuer(_clock);
    }

    public async ValueTask InitializeAsync() =>
        _app = await AuthTestApp.StartAsync(services => services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options => _issuer.ConfigureJwtBearer(options, Audience)));

    public async ValueTask DisposeAsync()
    {
        await _app.DisposeAsync();
        _issuer.Dispose();
    }

    [Fact]
    public async Task Get_WithDrLeeToken_RealJwtBearerSeesDrLeesClaims()
    {
        UseToken(_issuer.CreateToken(Personas.DrLee, Audience));

        var me = await _app.Client.GetFromJsonAsync<Me>("/me", TestContext.Current.CancellationToken);

        me.ShouldNotBeNull();
        me.ShouldSatisfyAllConditions(
            () => me.Sub.ShouldBe("synthetic-persona-dr-lee"),
            () => me.Name.ShouldBe("Dr. Lee"),
            () => me.Roles.ShouldBe([Roles.Clinician]));
    }

    [Fact]
    public async Task GetAudit_WithAvaToken_Returns200()
    {
        UseToken(_issuer.CreateToken(Personas.Ava, Audience));

        using var response = await GetAsync("/audit");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Get_TokenForAnotherContext_Returns401()
    {
        UseToken(_issuer.CreateToken(Personas.Cora, "carebridge-care-management"));

        using var response = await GetAsync("/me");

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Get_TokenFromAnotherIssuer_Returns401()
    {
        UseToken(_issuer.CreateToken(Personas.Cora, Audience, issuer: "https://attacker.example.com"));

        using var response = await GetAsync("/me");

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Get_TokenSignedWithAnotherKey_Returns401()
    {
        using var otherIssuer = new TestTokenIssuer(_clock);
        UseToken(otherIssuer.CreateToken(Personas.Cora, Audience));

        using var response = await GetAsync("/me");

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Get_AfterTokenLifetime_Returns401()
    {
        UseToken(_issuer.CreateToken(Personas.Cora, Audience, lifetime: TimeSpan.FromMinutes(5)));
        _clock.AdvanceMinutes(6);

        using var response = await GetAsync("/me");

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    private void UseToken(string token) =>
        _app.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

    private Task<HttpResponseMessage> GetAsync(string path) =>
        _app.Client.GetAsync(new Uri(path, UriKind.Relative), TestContext.Current.CancellationToken);
}
