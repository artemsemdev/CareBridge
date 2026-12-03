using CareBridge.BuildingBlocks.Security;
using CareBridge.BuildingBlocks.Security.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace BuildingBlocks.Security.Tests;

/// <summary>
/// A service fails to start rather than fail open (ADR-018 §3): without its trust settings, or with an HTTP authority or
/// issuer outside Development. With them, the JwtBearer handler is configured as the ADR requires, with the issuer from
/// the discovery document (Keycloak) or exactly the configured one (Entra External ID, #203).
/// </summary>
public sealed class StartupTests
{
    private const string Authority = "https://identity.example.com/realms/carebridge";

    private static readonly Dictionary<string, string?> Complete = new()
    {
        ["CareBridge:Security:Authority"] = Authority,
        ["CareBridge:Security:Audience"] = "carebridge-monitoring",
        ["CareBridge:Security:AuthorizedParty"] = "carebridge-bff",
    };

    public static TheoryData<string> RequiredSettings => ["Authority", "Audience", "AuthorizedParty"];

    [Theory]
    [MemberData(nameof(RequiredSettings))]
    public async Task Start_WithoutARequiredSetting_FailsWithAClearMessage(string setting)
    {
        var settings = new Dictionary<string, string?>(Complete) { [$"CareBridge:Security:{setting}"] = null };
        await using var app = Build(settings, Environments.Production);

        var exception = await Should.ThrowAsync<OptionsValidationException>(() => app.StartAsync(TestContext.Current.CancellationToken));

        exception.Message.ShouldContain($"CareBridge:Security:{setting} is not configured");
    }

    [Fact]
    public async Task Start_WithoutAnySetting_ListsEveryMissingSetting()
    {
        await using var app = Build([], Environments.Production);

        var exception = await Should.ThrowAsync<OptionsValidationException>(() => app.StartAsync(TestContext.Current.CancellationToken));

        exception.Failures.Count().ShouldBe(3);
    }

    [Fact]
    public async Task Start_HttpAuthorityInProduction_Fails()
    {
        var settings = new Dictionary<string, string?>(Complete) { ["CareBridge:Security:Authority"] = "http://localhost:8080/realms/carebridge" };
        await using var app = Build(settings, Environments.Production);

        var exception = await Should.ThrowAsync<OptionsValidationException>(() => app.StartAsync(TestContext.Current.CancellationToken));

        exception.Message.ShouldContain("must use HTTPS outside the Development environment");
    }

    [Theory]
    [InlineData("Development", null)]
    [InlineData("Production", "true")]
    public async Task Start_HttpAuthority_IsAllowedInDevelopmentOrExplicitly(string environment, string? allowHttpMetadata)
    {
        var settings = new Dictionary<string, string?>(Complete)
        {
            ["CareBridge:Security:Authority"] = "http://localhost:8080/realms/carebridge",
            ["CareBridge:Security:AllowHttpMetadata"] = allowHttpMetadata,
        };
        await using var app = Build(settings, environment);

        await app.StartAsync(TestContext.Current.CancellationToken);

        Bearer(app).RequireHttpsMetadata.ShouldBeFalse();
    }

    [Fact]
    public async Task JwtBearer_IsConfiguredAsAdr018Requires()
    {
        await using var app = Build(Complete, Environments.Production);
        await app.StartAsync(TestContext.Current.CancellationToken);

        var options = Bearer(app);
        var parameters = options.TokenValidationParameters;

        options.ShouldSatisfyAllConditions(
            () => options.Authority.ShouldBe(Authority),
            () => options.RequireHttpsMetadata.ShouldBeTrue(),
            () => options.MapInboundClaims.ShouldBeFalse(),
            () => options.SaveToken.ShouldBeFalse(),
            () => parameters.ValidateIssuer.ShouldBeTrue(),
            () => parameters.ValidateAudience.ShouldBeTrue(),
            () => parameters.ValidAudience.ShouldBe("carebridge-monitoring"),
            () => parameters.ValidateLifetime.ShouldBeTrue(),
            () => parameters.RequireExpirationTime.ShouldBeTrue(),
            () => parameters.RequireSignedTokens.ShouldBeTrue(),
            () => parameters.ValidAlgorithms.ShouldBe([SecurityAlgorithms.RsaSha256]),
            () => parameters.NameClaimType.ShouldBe(CareBridgeClaimTypes.Name),
            () => parameters.RoleClaimType.ShouldBe(CareBridgeClaimTypes.Roles),
            () => parameters.ClockSkew.ShouldBe(TimeSpan.FromSeconds(30)));
    }

    [Fact]
    public async Task JwtBearer_WithoutAnIssuer_TakesItFromTheDiscoveryDocument()
    {
        // Keycloak (run mode): the authority is the issuer, so nothing restricts iss beyond the discovery document.
        await using var app = Build(Complete, Environments.Production);
        await app.StartAsync(TestContext.Current.CancellationToken);

        var parameters = Bearer(app).TokenValidationParameters;

        parameters.ShouldSatisfyAllConditions(
            () => parameters.ValidateIssuer.ShouldBeTrue(),
            () => parameters.ValidIssuer.ShouldBeNull(),
            () => parameters.IssuerValidator.ShouldBeNull());
    }

    [Fact]
    public async Task JwtBearer_WithAnIssuer_AcceptsExactlyThatIssuer()
    {
        // Entra External ID (publish mode): the discovery document under the tenant's subdomain, the issuer under its ID.
        const string tenant = "11111111-1111-4111-8111-111111111111";
        const string authority = $"https://carebridgetest.ciamlogin.com/{tenant}/v2.0";
        const string issuer = $"https://{tenant}.ciamlogin.com/{tenant}/v2.0";
        var settings = new Dictionary<string, string?>(Complete)
        {
            ["CareBridge:Security:Authority"] = authority,
            ["CareBridge:Security:Issuer"] = issuer,
        };
        await using var app = Build(settings, Environments.Production);
        await app.StartAsync(TestContext.Current.CancellationToken);

        var options = Bearer(app);
        var parameters = options.TokenValidationParameters;

        options.ShouldSatisfyAllConditions(
            () => options.Authority.ShouldBe(authority),
            () => options.RequireHttpsMetadata.ShouldBeTrue(),
            () => parameters.ValidIssuer.ShouldBe(issuer),
            () => parameters.IssuerValidator.ShouldNotBeNull(),
            () => parameters.IssuerValidator!(issuer, null!, parameters).ShouldBe(issuer),
            () => Should.Throw<SecurityTokenInvalidIssuerException>(() => parameters.IssuerValidator!(authority, null!, parameters)));
    }

    [Theory]
    [InlineData("/relative/v2.0", "CareBridge:Security:Issuer must be an absolute http(s) URL")]
    [InlineData("", "CareBridge:Security:Issuer must be an absolute http(s) URL")]
    [InlineData("http://issuer.example.com/v2.0", "CareBridge:Security:Issuer must use HTTPS outside the Development environment")]
    public async Task Start_WithAnInvalidIssuer_Fails(string issuer, string message)
    {
        var settings = new Dictionary<string, string?>(Complete) { ["CareBridge:Security:Issuer"] = issuer };
        await using var app = Build(settings, Environments.Production);

        var exception = await Should.ThrowAsync<OptionsValidationException>(() => app.StartAsync(TestContext.Current.CancellationToken));

        exception.Message.ShouldContain(message);
    }

    [Theory]
    [InlineData("carebridge-bff", "CareBridge:Security:MachineClients must not contain the authorized party 'carebridge-bff'")]
    [InlineData(" ", "CareBridge:Security:MachineClients has an empty entry")]
    public async Task Start_WithAnInvalidMachineClient_Fails(string client, string message)
    {
        var settings = new Dictionary<string, string?>(Complete) { ["CareBridge:Security:MachineClients:0"] = client };
        await using var app = Build(settings, Environments.Production);

        var exception = await Should.ThrowAsync<OptionsValidationException>(() => app.StartAsync(TestContext.Current.CancellationToken));

        exception.Message.ShouldContain(message);
    }

    [Fact]
    public async Task Start_WithAMachineClient_TrustsItBesidesTheBff()
    {
        var settings = new Dictionary<string, string?>(Complete) { ["CareBridge:Security:MachineClients:0"] = "carebridge-device-simulator" };
        await using var app = Build(settings, Environments.Production);

        await app.StartAsync(TestContext.Current.CancellationToken);

        app.Services.GetRequiredService<IOptions<CareBridgeSecurityOptions>>().Value.MachineClients.ShouldBe(["carebridge-device-simulator"]);
    }

    private static JwtBearerOptions Bearer(WebApplication app) =>
        app.Services.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get(JwtBearerDefaults.AuthenticationScheme);

    private static WebApplication Build(Dictionary<string, string?> settings, string environment)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(settings);
        builder.AddCareBridgeSecurity();
        return builder.Build();
    }
}
