using Azure.Core;
using Azure.Messaging.ServiceBus;

namespace CareBridge.Bff;

/// <summary>
/// The BFF's one Service Bus connection: the live updates read their subscriptions with it (#81), the access audit sends
/// its events with it (#85). No Wolverine: plain <see cref="ServiceBusClient"/> processors and senders.
/// </summary>
/// <remarks>
/// <para>
/// One <see cref="ServiceBusClient"/> per process, as the Azure SDK recommends: a client is one AMQP connection, and its
/// processors and senders share it. A connection each would also count twice against the namespace's connection quota,
/// which the Service Bus emulator keeps low.
/// </para>
/// <para>
/// <c>ConnectionStrings:messaging</c> decides how to connect, as in the messaging building block: a connection string
/// (the emulator) as it is, a namespace (Azure) with the host's <see cref="TokenCredential"/>, the BFF's managed identity
/// with the Azure Service Bus Data Receiver and Data Sender roles. Without the setting the BFF runs without either (the
/// component tests), and <see cref="Client"/> is <see langword="null"/>.
/// </para>
/// <para>
/// The container disposes the client after the hosted services have stopped, so neither user closes it.
/// </para>
/// </remarks>
internal sealed class BffServiceBus : IAsyncDisposable
{
    /// <summary>The connection name of the Service Bus namespace: the AppHost resource name.</summary>
    public const string ConnectionName = "messaging";

    private readonly Lazy<ServiceBusClient?> _client;

    /// <summary>Initializes a new instance of the <see cref="BffServiceBus"/> class.</summary>
    /// <param name="configuration">The configuration, for <c>ConnectionStrings:messaging</c>.</param>
    /// <param name="services">The services, for the credential.</param>
    public BffServiceBus(IConfiguration configuration, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(services);

        var connection = configuration.GetConnectionString(ConnectionName);
        IsConfigured = !string.IsNullOrWhiteSpace(connection);
        _client = new Lazy<ServiceBusClient?>(
            () => IsConfigured ? CreateClient(connection!, services) : null,
            LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <summary>Gets a value indicating whether <c>ConnectionStrings:messaging</c> is set.</summary>
    public bool IsConfigured { get; }

    /// <summary>Gets the shared client, created on first use, or <see langword="null"/> without a connection setting.</summary>
    public ServiceBusClient? Client => _client.Value;

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_client.IsValueCreated && _client.Value is { } client)
        {
            await client.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static ServiceBusClient CreateClient(string connection, IServiceProvider services)
    {
        var options = new ServiceBusClientOptions { TransportType = ServiceBusTransportType.AmqpTcp };
        if (connection.Contains("Endpoint=", StringComparison.OrdinalIgnoreCase))
        {
            return new ServiceBusClient(connection, options);
        }

        // Azure: what Aspire publishes is the namespace's endpoint, https://<name>.servicebus.windows.net:443/.
        var host = Uri.TryCreate(connection, UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.Host)
            ? uri.Host
            : connection.Trim().TrimEnd('/');
        return new ServiceBusClient(host, services.GetRequiredService<TokenCredential>(), options);
    }
}
