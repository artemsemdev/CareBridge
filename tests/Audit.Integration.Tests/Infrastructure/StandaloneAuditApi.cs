using System.Net.Http.Headers;
using Audit.Api.Infrastructure.Persistence;
using Audit.Api.Tests.Infrastructure;
using CareBridge.BuildingBlocks.Contracts;
using CareBridge.BuildingBlocks.Testing.Auth;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Wolverine;

namespace Audit.Integration.Tests.Infrastructure;

/// <summary>
/// A real audit API host of its own, on a database of its own as that database's runtime login, without a broker (the
/// Service Bus transport is stubbed): for the tests that break the chain on purpose or restart the host, which must not
/// touch the shared fixture's log. Events go to the consumer in process.
/// </summary>
/// <param name="database">The database.</param>
/// <param name="tokens">The token issuer the API trusts.</param>
internal sealed class StandaloneAuditApi(AuditDatabase database, TestTokenIssuer tokens) : WebApplicationFactory<Program>
{
    /// <summary>Creates a client that calls the API as <paramref name="persona"/>.</summary>
    /// <param name="persona">The persona.</param>
    /// <returns>The client.</returns>
    public HttpClient CreateClient(Persona persona)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.CreateToken(persona, AuditIntegrationFixture.Audience));
        return client;
    }

    /// <summary>Hands events to the consumer in process, one after the other.</summary>
    /// <param name="events">The events.</param>
    /// <returns>A task that completes when every event is audited.</returns>
    public async Task AuditAsync(params IIntegrationEvent[] events)
    {
        foreach (var integrationEvent in events)
        {
            await using var scope = Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IMessageBus>().InvokeAsync(integrationEvent, TestContext.Current.CancellationToken);
        }
    }

    /// <inheritdoc />
    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();

        // The host's pooled connections to its own database would otherwise stay open (idle) and use up the server's
        // connection slots across the many databases of a test run.
        Npgsql.NpgsqlConnection.ClearAllPools();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseCareBridgeTestTokens(tokens, AuditIntegrationFixture.Audience);
        builder.UseSetting($"ConnectionStrings:{AuditDbContext.ConnectionName}", database.RuntimeConnectionString);
        builder.UseSetting("ConnectionStrings:messaging", "Endpoint=sb://localhost;SharedAccessKeyName=unused;SharedAccessKey=unused;UseDevelopmentEmulator=true");
        builder.UseSetting("Messaging:Durability", "Solo");
        builder.UseSetting("Logging:LogLevel:Default", "Warning");
        builder.ConfigureServices(services => services.DisableAllExternalWolverineTransports());
    }
}
