using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace BuildingBlocks.Messaging.Tests.Infrastructure;

/// <summary>
/// A TCP relay between a service and the Service Bus emulator's AMQP port, so a test can take the broker away from one
/// service and give it back without restarting anything: <see cref="Cut"/> drops every open connection and refuses new
/// ones, <see cref="Restore"/> lets connections through again.
/// </summary>
internal sealed partial class BrokerProxy : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly string _targetHost;
    private readonly int _targetPort;
    private readonly ConcurrentDictionary<TcpClient, byte> _connections = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _acceptLoop;
    private volatile bool _cut;

    /// <summary>Initializes a new instance of the <see cref="BrokerProxy"/> class and starts relaying.</summary>
    /// <param name="brokerConnectionString">The emulator's connection string.</param>
    public BrokerProxy(string brokerConnectionString)
    {
        var endpoint = EndpointPattern().Match(brokerConnectionString);
        if (!endpoint.Success)
        {
            throw new ArgumentException("The connection string has no 'Endpoint=sb://host:port'.", nameof(brokerConnectionString));
        }

        _targetHost = endpoint.Groups["host"].Value;
        _targetPort = endpoint.Groups["port"].Success ? int.Parse(endpoint.Groups["port"].Value, System.Globalization.CultureInfo.InvariantCulture) : 5672;
        _listener.Start();
        ConnectionString = EndpointPattern().Replace(
            brokerConnectionString,
            $"Endpoint=sb://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}",
            1);
        _acceptLoop = Task.Run(AcceptAsync);
    }

    /// <summary>Gets the connection string that goes through the proxy.</summary>
    public string ConnectionString { get; }

    /// <summary>Drops every open connection and refuses new ones: the broker is "down" for whoever uses the proxy.</summary>
    public void Cut()
    {
        _cut = true;
        foreach (var connection in _connections.Keys)
        {
            Close(connection);
        }
    }

    /// <summary>Lets connections through again.</summary>
    public void Restore() => _cut = false;

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Stop();
        Cut();
        try
        {
            await _acceptLoop;
        }
        catch (OperationCanceledException)
        {
        }

        _stop.Dispose();
    }

    [GeneratedRegex(@"Endpoint=sb://(?<host>[^:;/]+)(:(?<port>\d+))?")]
    private static partial Regex EndpointPattern();

    private static async Task PumpAsync(NetworkStream from, NetworkStream to, CancellationToken cancellationToken)
    {
        try
        {
            await from.CopyToAsync(to, cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException or OperationCanceledException or SocketException)
        {
            // The other side closed, or the proxy cut the connection.
        }
    }

    private void Close(TcpClient connection)
    {
        if (_connections.TryRemove(connection, out _))
        {
            connection.Dispose();
        }
    }

    private async Task AcceptAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient inbound;
            try
            {
                inbound = await _listener.AcceptTcpClientAsync(_stop.Token);
            }
            catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException or SocketException)
            {
                return;
            }

            if (_cut)
            {
                inbound.Dispose();
                continue;
            }

            _ = Task.Run(() => RelayAsync(inbound));
        }
    }

    private async Task RelayAsync(TcpClient inbound)
    {
        var outbound = new TcpClient();
        _connections[inbound] = 0;
        _connections[outbound] = 0;
        try
        {
            await outbound.ConnectAsync(_targetHost, _targetPort, _stop.Token);
            var inboundStream = inbound.GetStream();
            var outboundStream = outbound.GetStream();
            await Task.WhenAny(
                PumpAsync(inboundStream, outboundStream, _stop.Token),
                PumpAsync(outboundStream, inboundStream, _stop.Token));
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException or OperationCanceledException or SocketException)
        {
            // The broker refused, or the proxy is stopping.
        }
        finally
        {
            Close(inbound);
            Close(outbound);
        }
    }
}
