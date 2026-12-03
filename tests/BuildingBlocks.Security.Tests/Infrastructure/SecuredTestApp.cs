using CareBridge.BuildingBlocks.Security;
using CareBridge.BuildingBlocks.Testing.Auth;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BuildingBlocks.Security.Tests.Infrastructure;

/// <summary>
/// An in-memory service wired like a context's Api: ServiceDefaults' health probes, <c>AddCareBridgeSecurity</c> with the
/// real JwtBearer handler, and a <see cref="TestTokenIssuer"/> it trusts through <c>UseCareBridgeTestTokens</c> (Keycloak's
/// shape) or, with a <c>trust</c> callback, through another identity provider's settings (<see cref="EntraTestTenant"/>).
/// </summary>
internal sealed class SecuredTestApp : IAsyncDisposable
{
    public const string Audience = "carebridge-care-management";

    private readonly WebApplication _app;

    private SecuredTestApp(WebApplication app, TestTokenIssuer tokens)
    {
        _app = app;
        Tokens = tokens;
    }

    public TestTokenIssuer Tokens { get; }

    public IServiceProvider Services => _app.Services;

    /// <summary>The endpoints of a well-behaved context: one permission each, plus the probes.</summary>
    public static void MapCaseEndpoints(IEndpointRouteBuilder endpoints)
    {
        var cases = endpoints.MapGroup("/api/v1/cases");
        cases.MapPost("/", () => Results.Created()).RequirePermission(Permissions.Cases.Write);
        cases.MapGet("/{id:guid}", (Guid id) => Results.Ok(new { id })).RequirePermission(Permissions.Cases.Read);
        endpoints.MapGet("/api/v1/audit/entries", () => Results.Ok()).RequirePermission(Permissions.Audit.Read);
        endpoints.MapGet("/api/v1/me", (ICurrentActor actor) => Results.Ok(actor.Actor)).RequirePermission(Permissions.Notifications.Inbox);
    }

    public static async Task<SecuredTestApp> StartAsync(
        Action<IEndpointRouteBuilder> mapEndpoints,
        string environment = "Production",
        Action<IWebHostBuilder, TestTokenIssuer>? trust = null)
    {
        var tokens = new TestTokenIssuer();
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.AddDefaultHealthChecks();
        builder.AddCareBridgeSecurity();
        if (trust is null)
        {
            builder.WebHost.UseCareBridgeTestTokens(tokens, Audience);
        }
        else
        {
            // Another identity provider's settings (EntraTestTenant), with the same test signing key.
            trust(builder.WebHost, tokens);
        }

        var app = builder.Build();
        app.UseCareBridgeSecurity();
        app.MapDefaultEndpoints();
        mapEndpoints(app);

        await app.StartAsync(TestContext.Current.CancellationToken);
        return new SecuredTestApp(app, tokens);
    }

    public HttpClient CreateClient() => _app.GetTestClient();

    public AuthorizationMatrixClient CreateMatrixClient() => new(CreateClient(), Tokens, Audience);

    public async ValueTask DisposeAsync()
    {
        await _app.DisposeAsync();
        Tokens.Dispose();
    }
}
