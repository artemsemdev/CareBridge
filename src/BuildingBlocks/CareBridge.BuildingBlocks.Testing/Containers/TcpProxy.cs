using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace CareBridge.BuildingBlocks.Testing.Containers;

/// <summary>
/// A TCP relay between a service under test and a dependency in a container (PostgreSQL, the Service Bus emulator), so a
/// resilience test can take the dependency away and give it back (#92): <see cref="Cut"/> drops every open connection and
/// refuses new ones, <see cref="Restore"/> lets connections through again. The service keeps one address, the proxy's,
/// even when the container behind it restarts on another host port: the target is resolved for every new connection.
/// </summary>
public sealed class TcpProxy : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly Func<DnsEndPoint> _target;
    private readonly ConcurrentDictionary<TcpClient, byte> _connections = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _acceptLoop;
    private volatile bool _cut;

    /// <summary>Initializes a new instance of the <see cref="TcpProxy"/> class and starts relaying.</summary>
    /// <param name="target">Where to relay a new connection to, resolved per connection.</param>
    public TcpProxy(Func<DnsEndPoint> target)
    {
        _target = target ?? throw new ArgumentNullException(nameof(target));
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _acceptLoop = Task.Run(AcceptAsync);
    }

    /// <summary>Gets the loopback port the proxy listens on.</summary>
    public int Port { get; }

    /// <summary>Gets a value indicating whether the proxy refuses connections.</summary>
    public bool IsCut => _cut;

    /// <summary>Drops every open connection and refuses new ones: the dependency is "down" for whoever uses the proxy.</summary>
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
        await _stop.CancelAsync().ConfigureAwait(false);
        _listener.Stop();
        Cut();
        try
        {
            await _acceptLoop.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        _stop.Dispose();
    }

    private static async Task PumpAsync(NetworkStream from, NetworkStream to, CancellationToken cancellationToken)
    {
        try
        {
            await from.CopyToAsync(to, cancellationToken).ConfigureAwait(false);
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
                inbound = await _listener.AcceptTcpClientAsync(_stop.Token).ConfigureAwait(false);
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
            var target = _target();
            await outbound.ConnectAsync(target.Host, target.Port, _stop.Token).ConfigureAwait(false);
            var inboundStream = inbound.GetStream();
            var outboundStream = outbound.GetStream();
            await Task.WhenAny(
                PumpAsync(inboundStream, outboundStream, _stop.Token),
                PumpAsync(outboundStream, inboundStream, _stop.Token)).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // A relay that cannot reach its target closes the client's connection, whatever the reason.
        catch (Exception)
#pragma warning restore CA1031
        {
            // The dependency refused (it is stopped), or the proxy is stopping.
        }
        finally
        {
            Close(inbound);
            Close(outbound);
        }
    }
}
