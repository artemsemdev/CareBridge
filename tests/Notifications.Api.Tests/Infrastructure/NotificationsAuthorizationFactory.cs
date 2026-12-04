using CareBridge.BuildingBlocks.Testing.Auth;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Hosting;
using Notifications.Api.Infrastructure.Email;
using Notifications.Api.Infrastructure.Persistence;
using Wolverine;

namespace Notifications.Api.Tests.Infrastructure;

/// <summary>
/// The real Notifications API for the authorization tests, without Docker: the real JwtBearer handler and policies, a
/// token issuer the API trusts, and the authorization probe, which answers an authorized probe request before the
/// endpoint runs. The API never reaches its database or broker: the connection strings are unused placeholders and
/// Wolverine's persistence and transports are disabled. Runs in the Production environment, the surface that is
/// deployed (Development adds the OpenAPI and Scalar endpoints, which the fallback policy covers).
/// </summary>
public sealed class NotificationsAuthorizationFactory : WebApplicationFactory<Program>
{
    /// <summary>Gets the issuer of the tokens the API trusts.</summary>
    public TestTokenIssuer Tokens { get; } = new();

    /// <summary>Creates the client that sends the matrix requests.</summary>
    /// <returns>The client.</returns>
    public AuthorizationMatrixClient CreateMatrixClient() =>
        new(CreateClient(), Tokens, NotificationsApiFactory.Audience);

    /// <inheritdoc />
    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        Tokens.Dispose();
    }

    /// <inheritdoc />
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.UseEnvironment(Environments.Production);
        builder.UseCareBridgeTestTokens(Tokens, NotificationsApiFactory.Audience);

        // Placeholders without credentials: nothing connects to them.
        builder.UseSetting($"ConnectionStrings:{NotificationsDbContext.ConnectionName}", "Host=localhost;Database=unused");
        builder.UseSetting("ConnectionStrings:messaging", "Endpoint=sb://localhost;SharedAccessKeyName=unused;SharedAccessKey=unused;UseDevelopmentEmulator=true");
        builder.UseSetting($"ConnectionStrings:{EmailOptions.SmtpConnectionName}", "Endpoint=smtp://localhost:1");
        builder.UseSetting("Logging:LogLevel:Default", "Warning");
        builder.ConfigureServices(services =>
        {
            services.DisableAllWolverineMessagePersistence();
            services.DisableAllExternalWolverineTransports();
        });
    }
}
