using System.Net.Http.Headers;
using Audit.Api.Infrastructure.Persistence;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Containers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Wolverine;

// One PostgreSQL 18 container for the whole assembly; every factory creates its own empty database.
[assembly: AssemblyFixture(typeof(PostgresFixture))]

namespace Audit.Api.Tests.Infrastructure;

/// <summary>
/// The real Audit API on a fresh PostgreSQL database that the real migrator has migrated (EF Core migrations, the
/// writer role, Wolverine's message store, the runtime login), connected as the runtime login, which can only read and
/// insert audit records, as in the AppHost. Wolverine's external transports are stubbed: tests hand events to the
/// handler in process (<c>IMessageBus.InvokeAsync</c>); Audit.Integration.Tests covers the broker. Share it through
/// <see cref="AuditApiTestGroup"/> in <c>[IntegrationFact]</c> tests.
/// </summary>
/// <remarks>
/// Every endpoint requires a token (ADR-018): the API trusts the factory's <see cref="Tokens"/> issuer, through the real
/// JwtBearer handler, and <see cref="CreateClient(Persona)"/> signs requests in as a persona.
/// </remarks>
/// <param name="postgres">The assembly's PostgreSQL server.</param>
public sealed class AuditApiFactory(PostgresFixture postgres) : WebApplicationFactory<Program>, IAsyncLifetime
{
    // Never opened: the Service Bus transport is stubbed (DisableAllExternalWolverineTransports).
    private const string StubbedBroker = "Endpoint=sb://localhost;SharedAccessKeyName=unused;SharedAccessKey=unused;UseDevelopmentEmulator=true";

    /// <summary>
    /// The audience the context accepts: <c>carebridge-{context}</c>, as the AppHost's <c>WithCareBridgeIdentity</c> passes
    /// it. Add the audience to infra/keycloak/carebridge-realm.json when the context joins the AppHost.
    /// </summary>
    public const string Audience = "carebridge-audit";

    private AuditDatabase? _database;

    /// <summary>Gets the API's database.</summary>
    public AuditDatabase Database => _database ?? throw new InvalidOperationException(
        "The database is not ready. Use the factory only in [IntegrationFact] tests, which are skipped without Docker.");

    /// <summary>Gets the issuer of the tokens the API trusts.</summary>
    public TestTokenIssuer Tokens { get; } = new();

    /// <summary>Creates a client that calls the API as <paramref name="persona"/>, with a token for <see cref="Audience"/>.</summary>
    /// <param name="persona">The persona.</param>
    /// <returns>The client.</returns>
    public HttpClient CreateClient(Persona persona)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Tokens.CreateToken(persona, Audience));
        return client;
    }

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        if (!DockerAvailability.ShouldRun)
        {
            return;
        }

        _database = await AuditDatabase.CreateAsync(postgres, "api", TestContext.Current.CancellationToken);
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

        var database = Database;

        builder.UseCareBridgeTestTokens(Tokens, Audience);
        builder.UseSetting($"ConnectionStrings:{AuditDbContext.ConnectionName}", database.RuntimeConnectionString);
        builder.UseSetting("ConnectionStrings:messaging", StubbedBroker);

        // One node per database: no leader election, so the durability agents start at once.
        builder.UseSetting("Messaging:Durability", "Solo");
        builder.ConfigureServices(services => services.DisableAllExternalWolverineTransports());
    }
}

/// <summary>
/// The tests that share one <see cref="AuditApiFactory"/> and one <see cref="AuditAuthorizationFactory"/>:
/// one host of each for all of them, and no two Wolverine hosts starting in parallel in one process, which Wolverine does
/// not support.
/// </summary>
[CollectionDefinition(Name)]
public sealed class AuditApiTestGroup : ICollectionFixture<AuditApiFactory>, ICollectionFixture<AuditAuthorizationFactory>
{
    /// <summary>The collection name.</summary>
    public const string Name = "Audit.Api";
}
