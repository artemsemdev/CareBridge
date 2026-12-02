using System.Security.Claims;
using CareBridge.BuildingBlocks.Security;
using CareBridge.BuildingBlocks.Testing.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BuildingBlocks.Testing.Tests.Auth;

/// <summary>
/// A tiny in-memory API with deny-by-default authorization (ADR-018 §3), to prove the auth helpers work with the real
/// ASP.NET Core authentication and authorization middleware.
/// </summary>
internal sealed class AuthTestApp : IAsyncDisposable
{
    public const string AuditReadPolicy = "audit.read";

    private readonly WebApplication _app;

    private AuthTestApp(WebApplication app)
    {
        _app = app;
        Client = app.GetTestClient();
    }

    public HttpClient Client { get; }

    public static async Task<AuthTestApp> StartAsync(Action<IServiceCollection> addAuthentication)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        addAuthentication(builder.Services);
        builder.Services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
            .AddPolicy(AuditReadPolicy, policy => policy.RequireRole(Roles.OpsManager, Roles.Auditor));

        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapGet("/me", (ClaimsPrincipal user) => new Me(
            user.FindFirst(CareBridgeClaimTypes.Subject)?.Value,
            user.Identity?.Name,
            [.. user.FindAll(CareBridgeClaimTypes.Roles).Select(claim => claim.Value)]));
        app.MapGet("/audit", () => Results.Ok()).RequireAuthorization(AuditReadPolicy);

        await app.StartAsync(TestContext.Current.CancellationToken);
        return new AuthTestApp(app);
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await _app.DisposeAsync();
    }
}

internal sealed record Me(string? Sub, string? Name, string[] Roles);
