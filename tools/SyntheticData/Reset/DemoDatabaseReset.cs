using Npgsql;

namespace CareBridge.SyntheticData.Reset;

/// <summary>
/// Empties the demo data of the six context databases before a run, so the generator can open its cases with their
/// fixed ids again: one <c>TRUNCATE ... RESTART IDENTITY CASCADE</c> per database, in one statement, with a short lock
/// timeout. It keeps the schema and what is not demo data (<see cref="SelectTables"/>): the migration history, insights'
/// projection version, and Wolverine's node and control tables. The APIs keep running; their next request sees empty
/// tables. Not the BFF's sessions (users stay signed in) and not Mailpit's inbox.
/// </summary>
/// <param name="databases">The databases.</param>
/// <param name="logger">The logger.</param>
internal sealed partial class DemoDatabaseReset(DemoDatabases databases, ILogger<DemoDatabaseReset> logger)
{
    /// <summary>The schema of Wolverine's tables (CareBridgeMessagingOptions.DefaultSchema).</summary>
    internal const string WolverineSchema = "wolverine";

    /// <summary>Wolverine's tables that hold messages: the inbox, the outbox and the dead letters. The rest are its nodes.</summary>
    internal static readonly IReadOnlySet<string> WolverineMessageTables = new HashSet<string>(StringComparer.Ordinal)
    {
        "wolverine_incoming_envelopes",
        "wolverine_outgoing_envelopes",
        "wolverine_dead_letters",
    };

    /// <summary>Tables that are not demo data, in any schema.</summary>
    internal static readonly IReadOnlySet<string> KeptTables = new HashSet<string>(StringComparer.Ordinal)
    {
        // EF Core's migration history.
        "__EFMigrationsHistory",
        // Insights' projection version: emptied, it would make the migrator rebuild the projections at its next start.
        "projection_rebuilds",
    };

    /// <summary>Empties every context database.</summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task.</returns>
    public async Task ResetAsync(CancellationToken cancellationToken)
    {
        foreach (var name in DemoDatabases.ContextDatabases)
        {
            await using var database = await databases.OpenAsync(name, cancellationToken);
            var tables = await ListTablesAsync(database.Connection, cancellationToken);
            var selected = SelectTables(tables);
            if (selected.Count == 0)
            {
                continue;
            }

            await using var command = database.Connection.CreateCommand();
            command.CommandText = $"SET lock_timeout = '10s'; {TruncateStatement(selected)}";
            await command.ExecuteNonQueryAsync(cancellationToken);
            LogEmptied(logger, name, selected.Count);
        }
    }

    /// <summary>Picks the tables to empty: every table except <see cref="KeptTables"/> and Wolverine's node tables.</summary>
    /// <param name="tables">The database's tables, as (schema, name).</param>
    /// <returns>The tables to empty, sorted.</returns>
    internal static IReadOnlyList<(string Schema, string Name)> SelectTables(IEnumerable<(string Schema, string Name)> tables) =>
    [
        .. tables
            .Where(table => !KeptTables.Contains(table.Name))
            .Where(table => table.Schema != WolverineSchema || WolverineMessageTables.Contains(table.Name))
            .OrderBy(table => table.Schema, StringComparer.Ordinal)
            .ThenBy(table => table.Name, StringComparer.Ordinal),
    ];

    /// <summary>The statement that empties the tables, with quoted identifiers.</summary>
    /// <param name="tables">The tables; at least one.</param>
    /// <returns>The statement.</returns>
    internal static string TruncateStatement(IReadOnlyList<(string Schema, string Name)> tables) =>
        $"TRUNCATE TABLE {string.Join(", ", tables.Select(table => $"{Quote(table.Schema)}.{Quote(table.Name)}"))} RESTART IDENTITY CASCADE;";

    private static string Quote(string identifier) => $"\"{identifier.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";

    private static async Task<List<(string Schema, string Name)>> ListTablesAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT table_schema, table_name FROM information_schema.tables "
            + "WHERE table_type = 'BASE TABLE' AND table_schema NOT IN ('pg_catalog', 'information_schema') AND table_schema NOT LIKE 'pg_%'";
        var tables = new List<(string, string)>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            tables.Add((reader.GetString(0), reader.GetString(1)));
        }

        return tables;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Emptied {TableCount} tables of {Database}.")]
    private static partial void LogEmptied(ILogger logger, string database, int tableCount);
}
