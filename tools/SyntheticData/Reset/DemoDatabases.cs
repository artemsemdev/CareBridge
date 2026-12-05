using Azure.Core;
using CareBridge.BuildingBlocks.Data;
using CareBridge.BuildingBlocks.Data.Entra;
using Npgsql;

namespace CareBridge.SyntheticData.Reset;

/// <summary>
/// The databases the generator connects to directly, by their Aspire connection names: the six context databases it
/// empties before a run (<see cref="DemoDatabaseReset"/>) and the BFF's, where it records the run
/// (<see cref="DemoRunLog"/>). Everything else goes through the context APIs. In Azure the connection strings carry no
/// password and the generator signs in with its managed identity (<see cref="CareBridgeNpgsqlAuthentication"/>).
/// </summary>
/// <param name="configuration">The configuration with the connection strings.</param>
/// <param name="credential">The host's Entra credential, created only for a connection string without a password.</param>
internal sealed class DemoDatabases(IConfiguration configuration, Func<TokenCredential> credential)
{
    /// <summary>The BFF's database, which holds the demo runs.</summary>
    public const string BffDatabase = "bff-db";

    /// <summary>Gets the context databases the reset empties, in the order it empties them.</summary>
    public static IReadOnlyList<string> ContextDatabases { get; } =
    [
        "care-management-db",
        "monitoring-db",
        "coordination-db",
        "notifications-db",
        "audit-db",
        "insights-db",
    ];

    /// <summary>Opens a connection to a database.</summary>
    /// <param name="connectionName">The connection name, for example <c>monitoring-db</c>.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The open connection, with the data source that owns it.</returns>
    public async Task<DemoDatabaseConnection> OpenAsync(string connectionName, CancellationToken cancellationToken)
    {
        var dataSource = CareBridgeNpgsqlAuthentication.CreateDataSource(configuration.GetCareBridgeConnectionString(connectionName), credential);
        try
        {
            var connection = await dataSource.OpenConnectionAsync(cancellationToken);
            return new DemoDatabaseConnection(dataSource, connection);
        }
        catch
        {
            await dataSource.DisposeAsync();
            throw;
        }
    }
}

/// <summary>An open connection and the data source it came from; disposing it closes both.</summary>
/// <param name="dataSource">The data source.</param>
/// <param name="connection">The connection.</param>
internal sealed class DemoDatabaseConnection(NpgsqlDataSource dataSource, NpgsqlConnection connection) : IAsyncDisposable
{
    /// <summary>Gets the connection.</summary>
    public NpgsqlConnection Connection { get; } = connection;

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await Connection.DisposeAsync();
        await dataSource.DisposeAsync();
    }
}
