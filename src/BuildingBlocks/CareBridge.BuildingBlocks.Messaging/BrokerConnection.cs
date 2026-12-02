using Azure.Messaging.ServiceBus;

namespace CareBridge.BuildingBlocks.Messaging;

/// <summary>The Service Bus connection string of the context, kept out of logs and public types.</summary>
/// <param name="connectionString">The connection string from <c>ConnectionStrings:{BrokerConnectionName}</c>.</param>
internal sealed class BrokerConnection(string connectionString)
{
    public string ConnectionString { get; } = connectionString;

    public ServiceBusClient CreateClient(CareBridgeMessagingOptions options) =>
        new(ConnectionString, CreateClientOptions(options));

    public static void Configure(ServiceBusClientOptions client, CareBridgeMessagingOptions options)
    {
        client.TransportType = ServiceBusTransportType.AmqpTcp;
        client.RetryOptions.MaxRetries = options.BrokerMaxRetries;
        client.RetryOptions.TryTimeout = options.BrokerTryTimeout;
    }

    public override string ToString() => "Service Bus connection (redacted)";

    private static ServiceBusClientOptions CreateClientOptions(CareBridgeMessagingOptions options)
    {
        var client = new ServiceBusClientOptions();
        Configure(client, options);
        return client;
    }
}
