namespace CareBridge.SyntheticData.Reset;

/// <summary>
/// Records a finished run in the BFF's <c>demo_runs</c> table (the BFF's migrations own it), where
/// <c>GET /bff/demo/status</c> reads the time of the last reset and its seed for the demo banner. A row per run: the
/// seed and when the run completed. Nothing about a patient.
/// </summary>
/// <param name="databases">The databases.</param>
internal sealed class DemoRunLog(DemoDatabases databases)
{
    /// <summary>Records a run.</summary>
    /// <param name="seed">The seed of the dataset.</param>
    /// <param name="completedAt">When the run completed.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task.</returns>
    public async Task RecordAsync(int seed, DateTimeOffset completedAt, CancellationToken cancellationToken)
    {
        await using var database = await databases.OpenAsync(DemoDatabases.BffDatabase, cancellationToken);
        await using var command = database.Connection.CreateCommand();
        command.CommandText = "INSERT INTO demo_runs (id, seed, completed_at) VALUES ($1, $2, $3)";
        command.Parameters.Add(new() { Value = Guid.CreateVersion7(completedAt) });
        command.Parameters.Add(new() { Value = seed });
        command.Parameters.Add(new() { Value = completedAt.ToUniversalTime() });
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
