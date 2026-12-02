namespace CareBridge.BuildingBlocks.Data.Migrations;

/// <summary>
/// Collects the results of the migration workers in one host (normally one per migrator) and turns them into an
/// exit code. Registered as a singleton by <see cref="MigrationWorkerExtensions.AddMigrationWorker{TContext}"/>.
/// </summary>
public sealed class MigrationOutcome
{
    private int _expected;
    private int _succeeded;
    private int _failed;

    /// <summary>Gets a value indicating whether every worker has finished, or one has failed.</summary>
    public bool IsComplete => Volatile.Read(ref _failed) > 0 || Volatile.Read(ref _succeeded) == Volatile.Read(ref _expected);

    /// <summary>Gets a value indicating whether every registered worker finished successfully.</summary>
    public bool Succeeded => Volatile.Read(ref _failed) == 0 && Volatile.Read(ref _succeeded) == Volatile.Read(ref _expected);

    /// <summary>Gets the process exit code: 0 when <see cref="Succeeded"/>, otherwise 1.</summary>
    public int ExitCode => Succeeded ? 0 : 1;

    internal void Expect() => Interlocked.Increment(ref _expected);

    internal void ReportSuccess() => Interlocked.Increment(ref _succeeded);

    internal void ReportFailure() => Interlocked.Increment(ref _failed);
}
