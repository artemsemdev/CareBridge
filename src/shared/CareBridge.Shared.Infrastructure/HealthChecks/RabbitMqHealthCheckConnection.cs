using RabbitMQ.Client;

namespace CareBridge.Shared.Infrastructure.HealthChecks;

/// <summary>
/// Holds one long-lived RabbitMQ connection for the readiness probe.
/// AspNetCore.HealthChecks.Rabbitmq 9.x no longer creates connections itself, so the caller has to supply one.
/// The connection is created on first use and re-created if it is closed or could not be opened.
/// </summary>
internal sealed class RabbitMqHealthCheckConnection(IConnectionFactory connectionFactory) : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IConnection? _connection;

    public async Task<IConnection> GetConnectionAsync()
    {
        if (_connection is { IsOpen: true } open)
        {
            return open;
        }

        await _gate.WaitAsync();
        try
        {
            if (_connection is { IsOpen: true } current)
            {
                return current;
            }

            if (_connection is not null)
            {
                await _connection.DisposeAsync();
                _connection = null;
            }

            _connection = await connectionFactory.CreateConnectionAsync();
            return _connection;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_connection is not null)
        {
            await _connection.DisposeAsync();
        }

        _gate.Dispose();
    }
}
