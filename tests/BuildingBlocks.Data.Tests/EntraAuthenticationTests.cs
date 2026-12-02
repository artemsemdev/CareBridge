using System.Text;
using System.Text.Json;
using Azure.Core;
using Azure.Identity;
using BuildingBlocks.Data.Tests.Infrastructure;
using CareBridge.BuildingBlocks.Data;
using CareBridge.BuildingBlocks.Data.Entra;
using Data.Sample.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace BuildingBlocks.Data.Tests;

/// <summary>
/// PostgreSQL sign-in (#60): a connection string with a password (local, tests) is used as it is; one without (Azure,
/// Microsoft Entra only) gets the user name from the app's managed identity and a fresh access token per connection.
/// A fake <see cref="TokenCredential"/> stands in for Azure, so nothing here talks to Microsoft Entra ID.
/// </summary>
public sealed class EntraAuthenticationTests
{
    private const string IdentityName = "bff-identity-x7k2";

    private static readonly string IdentityResourceId =
        $"/subscriptions/00000000-0000-0000-0000-000000000000/resourcegroups/cb-dev-rg/providers/Microsoft.ManagedIdentity/userAssignedIdentities/{IdentityName}";

    [Theory]
    [InlineData("Host=localhost;Database=bff;Username=postgres;Password=local-only", false)]
    [InlineData("Host=cb-dev-psql.postgres.database.azure.com;Database=bff", true)]
    [InlineData("Host=cb-dev-psql.postgres.database.azure.com;Database=bff;Username=someone", true)]
    public void UsesEntraAuthentication_WhenTheConnectionStringHasNoPassword(string connectionString, bool expected) =>
        CareBridgeNpgsqlAuthentication.UsesEntraAuthentication(connectionString).ShouldBe(expected);

    [Fact]
    public void PasswordConnectionString_IsLeftAlone_AndNeverAsksForACredential()
    {
        var builder = new NpgsqlDataSourceBuilder("Host=localhost;Database=bff;Username=postgres;Password=local-only");

        builder.UseCareBridgeAuthentication(() => throw new InvalidOperationException("No credential locally."));

        builder.ConnectionStringBuilder.Username.ShouldBe("postgres");
        builder.ConnectionStringBuilder.SslMode.ShouldBe(SslMode.Prefer);
    }

    [Fact]
    public void EntraConnectionString_SignsInAsTheManagedIdentity_OverTls()
    {
        var credential = new FakeTokenCredential(password: "unused");
        var builder = new NpgsqlDataSourceBuilder("Host=cb-dev-psql.postgres.database.azure.com;Database=bff");

        builder.UseCareBridgeAuthentication(() => credential);

        // The user name is the identity's name, which Aspire also gives the PostgreSQL role it creates for the app.
        builder.ConnectionStringBuilder.Username.ShouldBe(IdentityName);
        builder.ConnectionStringBuilder.Password.ShouldBeNull();
        builder.ConnectionStringBuilder.SslMode.ShouldBe(SslMode.Require);
        credential.Scopes.ShouldBe(["https://management.azure.com/.default"]);
    }

    [Fact]
    public void EntraConnectionString_KeepsAnExplicitSslModeDisable_ForTestServers()
    {
        var builder = new NpgsqlDataSourceBuilder("Host=localhost;Database=bff;Username=postgres;SSL Mode=Disable");

        builder.UseCareBridgeAuthentication(() => new FakeTokenCredential(password: "unused"));

        builder.ConnectionStringBuilder.SslMode.ShouldBe(SslMode.Disable);
    }

    [Fact]
    public void Credential_IsTheUserAssignedManagedIdentity_WhenAzureClientIdIsSet()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [CareBridgeAzureCredential.ClientIdSetting] = "11111111-2222-3333-4444-555555555555" })
            .Build();

        CareBridgeAzureCredential.Create(configuration).ShouldBeOfType<ManagedIdentityCredential>();
        CareBridgeAzureCredential.Create(new ConfigurationBuilder().Build()).ShouldBeOfType<DefaultAzureCredential>();
    }

    [Fact]
    public void Credential_RegisteredByTheHost_IsTheOneEveryComponentUses()
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        var fake = new FakeTokenCredential(password: "unused");
        builder.Services.AddSingleton<TokenCredential>(fake);

        builder.Services.TryAddCareBridgeAzureCredential();
        builder.GetOrAddCareBridgeAzureCredential().ShouldBeSameAs(fake);

        using var host = builder.Build();
        host.Services.GetRequiredService<TokenCredential>().ShouldBeSameAs(fake);
    }

    [Fact]
    public void Credential_CreatedWhileConfiguring_ReplacesTheFactoryRegistration()
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        builder.Services.TryAddCareBridgeAzureCredential();

        var credential = builder.GetOrAddCareBridgeAzureCredential();

        using var host = builder.Build();
        host.Services.GetRequiredService<TokenCredential>().ShouldBeSameAs(credential);
        builder.Services.Count(descriptor => descriptor.ServiceType == typeof(TokenCredential)).ShouldBe(1);
    }

    /// <summary>
    /// Returns a JWT that names a user-assigned managed identity (<c>xms_mirid</c>) for any scope, and
    /// <paramref name="password"/> for the PostgreSQL scope, the way an Azure Database for PostgreSQL server accepts the
    /// identity's access token as the password.
    /// </summary>
    internal sealed class FakeTokenCredential(string password) : TokenCredential
    {
        private readonly List<string> _scopes = [];

        public IReadOnlyList<string> Scopes
        {
            get
            {
                lock (_scopes)
                {
                    return [.. _scopes];
                }
            }
        }

        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken)
        {
            var scope = requestContext.Scopes.Single();
            lock (_scopes)
            {
                _scopes.Add(scope);
            }

            var token = scope == CareBridgeNpgsqlAuthentication.EntraScope ? password : Jwt(new { xms_mirid = IdentityResourceId });
            return new AccessToken(token, DateTimeOffset.UtcNow.AddHours(1));
        }

        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            ValueTask.FromResult(GetToken(requestContext, cancellationToken));

        private static string Jwt(object payload) =>
            $"{Base64Url(new { alg = "none", typ = "JWT" })}.{Base64Url(payload)}.signature";

        private static string Base64Url(object value) =>
            Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value))).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}

/// <summary>
/// The same path against a real PostgreSQL 18 server: the connection string has no password, and the fake credential's
/// "access token" (the container's password) is what the server receives, for EF Core through
/// <c>AddCareBridgeDbContext</c> and for a plain data source (the messaging building block's message store).
/// </summary>
[Collection(PostgreSqlCollectionDefinition.Name)]
[Trait("Category", "Integration")]
public sealed class EntraAuthenticationIntegrationTests(PostgreSqlFixture postgres)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task DbContext_WithoutAPassword_ConnectsWithTheCredentialsToken()
    {
        var (connectionString, password) = await PasswordlessDatabaseAsync();
        var credential = new EntraAuthenticationTests.FakeTokenCredential(password);

        var builder = SampleHost.CreateBuilder(connectionString);
        builder.Services.AddSingleton<TokenCredential>(credential);
        builder.AddCareBridgeDbContext<SampleDbContext>(SampleDbContext.ConnectionName);
        using var host = builder.Build();
        await host.MigrateAsync();

        var (scope, context) = host.CreateContext();
        await using var _ = scope;
        (await context.SampleItems.CountAsync(CancellationToken)).ShouldBe(0);
        credential.Scopes.ShouldContain(CareBridgeNpgsqlAuthentication.EntraScope);
    }

    [Fact]
    public async Task DataSource_WithoutAPassword_ConnectsWithTheCredentialsToken()
    {
        var (connectionString, password) = await PasswordlessDatabaseAsync();
        var credential = new EntraAuthenticationTests.FakeTokenCredential(password);

        await using var dataSource = CareBridgeNpgsqlAuthentication.CreateDataSource(connectionString, () => credential);
        await using var command = dataSource.CreateCommand("SELECT current_user");

        (await command.ExecuteScalarAsync(CancellationToken)).ShouldBe("postgres");
    }

    [Fact]
    public async Task DataSource_WithAWrongToken_IsRefusedByTheServer()
    {
        var (connectionString, _) = await PasswordlessDatabaseAsync();

        await using var dataSource = CareBridgeNpgsqlAuthentication.CreateDataSource(
            connectionString,
            () => new EntraAuthenticationTests.FakeTokenCredential("not-the-password"));

        await Should.ThrowAsync<PostgresException>(async () => await dataSource.OpenConnectionAsync(CancellationToken));
    }

    /// <summary>A new database, its connection string without the password (TLS off: the container has none), and the password.</summary>
    private async Task<(string ConnectionString, string Password)> PasswordlessDatabaseAsync()
    {
        var builder = new NpgsqlConnectionStringBuilder(await postgres.CreateDatabaseAsync());
        var password = builder.Password!;
        builder.Password = null;
        builder.SslMode = SslMode.Disable;
        return (builder.ConnectionString, password);
    }
}
