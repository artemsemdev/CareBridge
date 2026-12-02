using Microsoft.Extensions.Hosting;
using Npgsql;

namespace MessagingSpike.Messaging;

/// <summary>
/// Spike-only: creates the business tables with idempotent DDL before Wolverine starts. Wolverine
/// creates its own envelope tables (AutoBuildMessageStorageOnStartup). M1 replaces this with EF Core
/// migrations that exclude the Wolverine tables.
/// </summary>
internal sealed class SchemaInitializer(string connectionString, string ddl) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(ddl, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
