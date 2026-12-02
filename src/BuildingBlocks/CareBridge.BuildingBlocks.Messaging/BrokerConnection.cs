using Azure.Core;
using Azure.Messaging.ServiceBus;

namespace CareBridge.BuildingBlocks.Messaging;

/// <summary>
/// How the context reaches its Service Bus namespace, kept out of logs and public types. The value of
/// <c>ConnectionStrings:{BrokerConnectionName}</c> decides (#60):
/// <list type="bullet">
/// <item><description>
/// <b>A connection string</b> (<c>Endpoint=sb://...;SharedAccessKeyName=...;SharedAccessKey=...</c>): the Service Bus
/// emulator locally and in tests.
/// </description></item>
/// <item><description>
/// <b>A namespace</b> (<c>https://cb-dev-sbns-xxxxxx.servicebus.windows.net:443/</c>, what Aspire publishes, or just the
/// host name): Azure, where the namespace has local (SAS) authentication disabled. The client signs in with the host's
/// <see cref="TokenCredential"/>, the app's managed identity.
/// </description></item>
/// </list>
/// </summary>
internal sealed class BrokerConnection
{
    private BrokerConnection(string? connectionString, string? fullyQualifiedNamespace, TokenCredential? credential)
    {
        ConnectionString = connectionString;
        FullyQualifiedNamespace = fullyQualifiedNamespace;
        Credential = credential;
    }

    /// <summary>Gets the connection string (emulator), or <see langword="null"/> when the client uses a credential.</summary>
    public string? ConnectionString { get; }

    /// <summary>Gets the namespace host name (Azure), or <see langword="null"/> with a connection string.</summary>
    public string? FullyQualifiedNamespace { get; }

    /// <summary>Gets the credential used with <see cref="FullyQualifiedNamespace"/>.</summary>
    public TokenCredential? Credential { get; }

    /// <summary>Gets a value indicating whether the client signs in with Microsoft Entra ID.</summary>
    public bool UsesCredential => FullyQualifiedNamespace is not null;

    /// <summary>Gets a value indicating whether a configured value is a namespace rather than a connection string.</summary>
    /// <param name="value">The value of <c>ConnectionStrings:{BrokerConnectionName}</c>.</param>
    /// <returns><see langword="true"/> for a namespace.</returns>
    public static bool IsNamespace(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        return !value.Contains("Endpoint=", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A connection with a connection string.</summary>
    /// <param name="connectionString">The connection string.</param>
    /// <returns>The connection.</returns>
    public static BrokerConnection FromConnectionString(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        return new BrokerConnection(connectionString, null, null);
    }

    /// <summary>A connection to a namespace with a credential.</summary>
    /// <param name="value">The namespace: a URL such as <c>https://name.servicebus.windows.net:443/</c> or the host name.</param>
    /// <param name="credential">The host's credential.</param>
    /// <returns>The connection.</returns>
    public static BrokerConnection FromNamespace(string value, TokenCredential credential)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        ArgumentNullException.ThrowIfNull(credential);

        var host = Uri.TryCreate(value, UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.Host) ? uri.Host : value.Trim().TrimEnd('/');
        if (Uri.CheckHostName(host) != UriHostNameType.Dns)
        {
            throw new InvalidOperationException(
                "The Service Bus connection is neither a connection string (Endpoint=...) nor a namespace such as "
                + "https://<namespace>.servicebus.windows.net:443/.");
        }

        return new BrokerConnection(null, host, credential);
    }

    public ServiceBusClient CreateClient(CareBridgeMessagingOptions options) =>
        UsesCredential
            ? new ServiceBusClient(FullyQualifiedNamespace, Credential, CreateClientOptions(options))
            : new ServiceBusClient(ConnectionString, CreateClientOptions(options));

    public static void Configure(ServiceBusClientOptions client, CareBridgeMessagingOptions options)
    {
        client.TransportType = ServiceBusTransportType.AmqpTcp;
        client.RetryOptions.MaxRetries = options.BrokerMaxRetries;
        client.RetryOptions.TryTimeout = options.BrokerTryTimeout;
    }

    public override string ToString() =>
        UsesCredential ? $"Service Bus namespace {FullyQualifiedNamespace} (Microsoft Entra ID)" : "Service Bus connection (redacted)";

    private static ServiceBusClientOptions CreateClientOptions(CareBridgeMessagingOptions options)
    {
        var client = new ServiceBusClientOptions();
        Configure(client, options);
        return client;
    }
}
