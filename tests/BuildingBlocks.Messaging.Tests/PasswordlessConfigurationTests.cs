using System.Text;
using System.Text.Json;
using Azure.Core;
using CareBridge.BuildingBlocks.Data.Entra;
using CareBridge.BuildingBlocks.Messaging;
using Messaging.Sample.Producer;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Wolverine;
using Wolverine.AzureServiceBus;

namespace BuildingBlocks.Messaging.Tests;

/// <summary>
/// How a context signs in to Service Bus and to its message store (#60). Locally both connection strings carry a
/// secret (the emulator's key, the container's password) and are used as they are. In Azure the broker setting is the
/// namespace's endpoint and the database connection string has no password: both sign in with the app's managed
/// identity, the one <see cref="TokenCredential"/> of the host. A fake credential stands in for Azure; nothing is started.
/// </summary>
public sealed class PasswordlessConfigurationTests
{
    private const string Emulator = "Endpoint=sb://localhost;SharedAccessKeyName=unused;SharedAccessKey=unused;UseDevelopmentEmulator=true";
    private const string LocalDatabase = "Host=localhost;Database=producer;Username=postgres;Password=unused";
    private const string AzureDatabase = "Host=cb-dev-psql.postgres.database.azure.com;Database=producer";

    [Theory]
    [InlineData("https://cb-dev-sb.servicebus.windows.net:443/")]
    [InlineData("cb-dev-sb.servicebus.windows.net")]
    public void Broker_Namespace_SignsInWithTheHostsCredential(string value)
    {
        var credential = new FakeCredential();
        var builder = Builder(value, credential);

        var broker = CareBridgeMessagingExtensions.ReadBrokerConnection(builder, CareBridgeMessagingExtensions.ReadOptions(builder.Configuration));

        broker.UsesCredential.ShouldBeTrue();
        broker.FullyQualifiedNamespace.ShouldBe("cb-dev-sb.servicebus.windows.net");
        broker.Credential.ShouldBeSameAs(credential);
        broker.ConnectionString.ShouldBeNull();
        broker.ToString().ShouldContain("cb-dev-sb.servicebus.windows.net");
    }

    [Fact]
    public void Broker_ConnectionString_IsUsedAsItIs_WithoutACredential()
    {
        var builder = Builder(Emulator, credential: null);

        var broker = CareBridgeMessagingExtensions.ReadBrokerConnection(builder, CareBridgeMessagingExtensions.ReadOptions(builder.Configuration));

        broker.UsesCredential.ShouldBeFalse();
        broker.ConnectionString.ShouldBe(Emulator);
        broker.Credential.ShouldBeNull();
        broker.ToString().ShouldNotContain("SharedAccessKey=unused");
        // No credential was needed, so none was registered.
        builder.Services.ShouldNotContain(descriptor => descriptor.ServiceType == typeof(TokenCredential));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not a host name")]
    [InlineData("https://")]
    public void Broker_WithoutAUsableValue_IsRejected(string value) =>
        Should.Throw<InvalidOperationException>(() =>
        {
            var builder = Builder(value, new FakeCredential());
            CareBridgeMessagingExtensions.ReadBrokerConnection(builder, CareBridgeMessagingExtensions.ReadOptions(builder.Configuration));
        });

    [Fact]
    public void ContextInAzure_UsesTheNamespaceAndTheManagedIdentity_ForTheTransportAndTheMessageStore()
    {
        var credential = new FakeCredential();
        using var app = ProducerApp.Build([], builder =>
        {
            builder.Services.AddSingleton<TokenCredential>(credential);
            Configure(builder, AzureDatabase, "https://cb-dev-sb.servicebus.windows.net:443/");
        });

        var transport = app.Services.GetRequiredService<WolverineOptions>().Transports.GetOrCreate<AzureServiceBusTransport>();
        transport.FullyQualifiedNamespace.ShouldBe("cb-dev-sb.servicebus.windows.net");
        transport.TokenCredential.ShouldBeSameAs(credential);
        transport.ConnectionString.ShouldBeNull();

        // The message store gets its own data source that signs in as the identity, with a fresh token per connection.
        var dataSource = app.Services.GetRequiredKeyedService<NpgsqlDataSource>(CareBridgeMessagingExtensions.MessageStoreDataSourceKey);
        new NpgsqlConnectionStringBuilder(dataSource.ConnectionString).Username.ShouldBe("producer-identity");
        new NpgsqlConnectionStringBuilder(dataSource.ConnectionString).SslMode.ShouldBe(SslMode.Require);
        app.Services.GetRequiredService<TokenCredential>().ShouldBeSameAs(credential);
    }

    [Fact]
    public void ContextLocally_UsesTheEmulatorConnectionString_AndThePasswordConnection()
    {
        using var app = ProducerApp.Build([], builder => Configure(builder, LocalDatabase, Emulator));

        var transport = app.Services.GetRequiredService<WolverineOptions>().Transports.GetOrCreate<AzureServiceBusTransport>();
        transport.ConnectionString.ShouldBe(Emulator);
        transport.TokenCredential.ShouldBeNull();
        app.Services.GetKeyedService<NpgsqlDataSource>(CareBridgeMessagingExtensions.MessageStoreDataSourceKey).ShouldBeNull();
    }

    private static HostApplicationBuilder Builder(string brokerValue, TokenCredential? credential)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:messaging"] = brokerValue });
        if (credential is not null)
        {
            builder.Services.AddSingleton(credential);
        }

        return builder;
    }

    private static void Configure(WebApplicationBuilder builder, string database, string broker) =>
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            // Never opened: the applications are built, not started.
            ["ConnectionStrings:sample-producer-db"] = database,
            ["ConnectionStrings:messaging"] = broker,
        });

    /// <summary>Hands out a JWT naming the user-assigned identity <c>producer-identity</c>, for any scope.</summary>
    private sealed class FakeCredential : TokenCredential
    {
        private static readonly string Token = string.Join('.', Base64Url("{\"alg\":\"none\"}"), Base64Url(JsonSerializer.Serialize(new
        {
            xms_mirid = "/subscriptions/00000000-0000-0000-0000-000000000000/resourcegroups/cb-dev-rg/providers/Microsoft.ManagedIdentity/userAssignedIdentities/producer-identity",
        })), "signature");

        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            new(Token, DateTimeOffset.UtcNow.AddHours(1));

        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            ValueTask.FromResult(GetToken(requestContext, cancellationToken));

        private static string Base64Url(string value) =>
            Convert.ToBase64String(Encoding.UTF8.GetBytes(value)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}
