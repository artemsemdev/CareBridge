using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CareBridge.BuildingBlocks.Testing.Auth;

/// <summary>
/// An authentication handler for component tests in which authentication itself is not under test. It signs in the
/// persona named in the <see cref="PersonaHeader"/> request header and leaves requests without the header anonymous,
/// so the endpoint's policies and the <c>FallbackPolicy</c> still decide between 200, 401 and 403.
/// </summary>
/// <remarks>
/// ADR-018 requires real token validation in the authorization-matrix and token tests (#50): use
/// <see cref="TestTokenIssuer"/> with the real <c>JwtBearer</c> handler there. This handler exists only in the test
/// harness; production code never creates a principal.
/// </remarks>
public sealed class TestAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    /// <summary>The authentication scheme name.</summary>
    public const string SchemeName = "CareBridgeTest";

    /// <summary>The request header that names the persona, for example <c>X-Test-Persona: cora</c>.</summary>
    public const string PersonaHeader = "X-Test-Persona";

    /// <inheritdoc />
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(PersonaHeader, out var values) || string.IsNullOrWhiteSpace(values))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        if (!Personas.TryGetByKey(values.ToString(), out var persona))
        {
            return Task.FromResult(AuthenticateResult.Fail($"Unknown test persona '{values}'."));
        }

        var ticket = new AuthenticationTicket(persona.ToPrincipal(SchemeName), SchemeName);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}

/// <summary>Registration and client helpers for <see cref="TestAuthHandler"/>.</summary>
public static class TestAuthenticationExtensions
{
    /// <summary>
    /// Registers <see cref="TestAuthHandler"/> and makes it the default authenticate and challenge scheme. Call it from
    /// <c>WebApplicationFactory.ConfigureTestServices</c>.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The authentication builder.</returns>
    public static AuthenticationBuilder AddTestAuthentication(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        return services
            .AddAuthentication(options =>
            {
                options.DefaultScheme = TestAuthHandler.SchemeName;
                options.DefaultAuthenticateScheme = TestAuthHandler.SchemeName;
                options.DefaultChallengeScheme = TestAuthHandler.SchemeName;
            })
            .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
    }

    /// <summary>Makes every request of the client act as a persona (through <see cref="TestAuthHandler"/>).</summary>
    /// <param name="client">The client.</param>
    /// <param name="persona">The persona.</param>
    /// <returns>The same client.</returns>
    public static HttpClient ActAs(this HttpClient client, Persona persona)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(persona);

        client.DefaultRequestHeaders.Remove(TestAuthHandler.PersonaHeader);
        client.DefaultRequestHeaders.Add(TestAuthHandler.PersonaHeader, persona.Key);
        return client;
    }
}
