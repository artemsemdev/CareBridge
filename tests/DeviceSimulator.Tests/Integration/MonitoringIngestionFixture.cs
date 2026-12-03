using System.Net.Http.Headers;
using CareBridge.BuildingBlocks.Data.Migrations;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Containers;
using CareBridge.DeviceSimulator;
using CareBridge.DeviceSimulator.Identity;
using CareBridge.DeviceSimulator.Monitoring;
using DeviceSimulator.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Monitoring.Api.Infrastructure.Persistence;
using Monitoring.Migrator;
using Wolverine;

namespace DeviceSimulator.Tests.Integration;

/// <summary>
/// The real Monitoring API on a fresh PostgreSQL 18 database migrated by the real migrator (seeders included), trusting
/// the device simulator as a machine client, and the simulator's own host (ServiceDefaults, its typed
/// <see cref="MonitoringClient"/> behind the client credentials handler and the standard resilience handler) pointed at it.
/// A <see cref="FakeIdentityProvider"/> plays Keycloak's token endpoint and hands out tokens of the API's test issuer;
/// Identity.Integration.Tests gets the same token from the real realm. The container starts only when an
/// <c>[IntegrationFact]</c> of the class runs.
/// </summary>
public sealed class MonitoringIngestionFixture : IAsyncLifetime
{
    /// <summary>The audience of the monitoring API.</summary>
    public const string Audience = "carebridge-monitoring";

    // A made-up value for the fake provider; never a real secret.
    private const string ClientSecret = "integration-test-placeholder";

    private readonly PostgresFixture _postgres = new();
    private MonitoringApi? _api;
    private IHost? _simulator;

    /// <summary>Gets the identity provider the simulator gets its tokens from.</summary>
    public FakeIdentityProvider Identity { get; private set; } = null!;

    /// <summary>Gets the monitoring API.</summary>
    public MonitoringApi Api => _api ?? throw new InvalidOperationException("Use the fixture only in [IntegrationFact] tests.");

    /// <summary>Gets the simulator's services.</summary>
    public IServiceProvider Simulator => _simulator?.Services ?? throw new InvalidOperationException("Use the fixture only in [IntegrationFact] tests.");

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        if (!DockerAvailability.ShouldRun)
        {
            return;
        }

        var cancellationToken = TestContext.Current.CancellationToken;
        await _postgres.InitializeAsync();
        var database = await _postgres.CreateDatabaseAsync("simulator", cancellationToken);
        (await MigrateAsync(database.ConnectionString, cancellationToken)).ShouldBe(0, "the migrator exits with 0");

        _api = new MonitoringApi(database);
        Identity = new FakeIdentityProvider(
            MachineClients.DeviceSimulator.ClientId,
            ClientSecret,
            () => _api.Tokens.CreateToken(MachineClients.DeviceSimulator));
        _simulator = BuildSimulator(_api, Identity);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        _simulator?.Dispose();
        if (_api is not null)
        {
            await _api.DisposeAsync();
        }

        await _postgres.DisposeAsync();
    }

    private static IHost BuildSimulator(MonitoringApi api, FakeIdentityProvider identity)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            DisableDefaults = true,
            EnvironmentName = Environments.Production,
        });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["DeviceSimulator:MonitoringBaseAddress"] = api.Server.BaseAddress.AbsoluteUri,
            ["CareBridge:ClientCredentials:Authority"] = FakeIdentityProvider.Authority,
            ["CareBridge:ClientCredentials:ClientId"] = MachineClients.DeviceSimulator.ClientId,
            ["CareBridge:ClientCredentials:ClientSecret"] = ClientSecret,
            ["CareBridge:ClientCredentials:AllowHttpMetadata"] = "true",
        });
        builder.AddServiceDefaults();
        builder.AddDeviceSimulator(addWorker: false);

        // The same pipelines as in the AppHost; only the last hop goes in-process instead of over the network.
        builder.Services.AddHttpClient<MonitoringClient>().ConfigurePrimaryHttpMessageHandler(() => api.Server.CreateHandler());
        builder.Services.AddHttpClient(ClientCredentialsTokenClient.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => new ForwardingHandler(identity.Handler));

        var host = builder.Build();
        return host;
    }

    private static async Task<int> MigrateAsync(string connectionString, CancellationToken cancellationToken)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            DisableDefaults = true,
            EnvironmentName = Environments.Development,
        });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"ConnectionStrings:{MonitoringDbContext.ConnectionName}"] = connectionString,
        });
        builder.AddMonitoringMigrator();

        using var host = builder.Build();
        return await host.RunMigrationWorkerAsync(cancellationToken);
    }

    /// <summary>The Monitoring API, trusting the device simulator besides the BFF.</summary>
    /// <param name="database">Its migrated database.</param>
    public sealed class MonitoringApi(PostgresDatabase database) : WebApplicationFactory<global::Program>
    {
        // Never opened: the Service Bus transport is stubbed (DisableAllExternalWolverineTransports).
        private const string StubbedBroker = "Endpoint=sb://localhost;SharedAccessKeyName=unused;SharedAccessKey=unused;UseDevelopmentEmulator=true";

        /// <summary>Gets the database.</summary>
        public PostgresDatabase Database => database;

        /// <summary>Gets the issuer of the tokens the API trusts.</summary>
        public TestTokenIssuer Tokens { get; } = new();

        /// <summary>Creates a client that calls the API as <paramref name="persona"/>.</summary>
        /// <param name="persona">The persona.</param>
        /// <returns>The client.</returns>
        public HttpClient CreateClient(Persona persona)
        {
            var client = CreateClient();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Tokens.CreateToken(persona, Audience));
            return client;
        }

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

            builder.UseCareBridgeTestTokens(Tokens, Audience, [MachineClients.DeviceSimulator]);
            builder.UseSetting($"ConnectionStrings:{MonitoringDbContext.ConnectionName}", database.ConnectionString);
            builder.UseSetting("ConnectionStrings:messaging", StubbedBroker);
            builder.UseSetting("Messaging:Durability", "Solo");
            builder.ConfigureServices(services => services.DisableAllExternalWolverineTransports());
        }
    }

    // HttpClientFactory disposes the primary handlers it rotates; the provider's handler outlives them.
    private sealed class ForwardingHandler(HttpMessageHandler inner) : HttpMessageHandler
    {
        private readonly HttpMessageInvoker _invoker = new(inner, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            _invoker.SendAsync(request, cancellationToken);

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _invoker.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
