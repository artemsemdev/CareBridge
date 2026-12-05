using System.Globalization;
using System.Net;
using CareBridge.BuildingBlocks.Testing.Categories;
using Npgsql;
using Testcontainers.PostgreSql;

namespace CareBridge.BuildingBlocks.Testing.Containers;

/// <summary>
/// One PostgreSQL 18 server in a Testcontainers container, shared by the tests that use the fixture.
/// Isolation comes from a <b>fresh database per test class</b>: call <see cref="CreateDatabaseAsync"/> in the test
/// class's <c>InitializeAsync</c> (or per test when a test needs empty tables). Creating a database takes a few
/// milliseconds, needs no cleanup between tests and works with EF Core migrations (test strategy §5.5).
/// </summary>
/// <remarks>
/// <para>
/// Share the server across a whole test assembly with
/// <c>[assembly: AssemblyFixture(typeof(PostgresFixture))]</c>, or per class with <c>IClassFixture</c>.
/// </para>
/// <para>
/// The superuser password is generated per run and never leaves the process. When Docker is not available and
/// not required (<see cref="DockerAvailability"/>), the container is not started and the
/// <see cref="IntegrationFactAttribute"/> tests that use the fixture are reported as skipped.
/// </para>
/// </remarks>
public class PostgresFixture : IAsyncLifetime
{
    /// <summary>The PostgreSQL image used by default (ADR-015: PostgreSQL 18).</summary>
    public const string DefaultImage = "postgres:18";

    private readonly PostgreSqlContainer _container;
    private bool _started;

    /// <summary>Initializes a new instance of the <see cref="PostgresFixture"/> class with <see cref="DefaultImage"/>.</summary>
    public PostgresFixture()
        : this(DefaultImage)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="PostgresFixture"/> class.</summary>
    /// <param name="image">The PostgreSQL image, for example <c>postgres:18</c>.</param>
    protected PostgresFixture(string image)
    {
        _container = new PostgreSqlBuilder(image)
            .WithPassword(GeneratedSecret.Create("Pg"))
            .Build();
    }

    /// <summary>Gets the connection string of the server's default <c>postgres</c> database.</summary>
    public string ServerConnectionString => EnsureStarted()._container.GetConnectionString();

    /// <summary>
    /// Gets the server's address on the host. It changes when the server restarts (<see cref="StartServerAsync"/>):
    /// put a <see cref="TcpProxy"/> in front of it when a service must keep one address across a restart.
    /// </summary>
    public DnsEndPoint ServerEndPoint
    {
        get
        {
            var container = EnsureStarted()._container;
            return new DnsEndPoint(container.Hostname, container.GetMappedPublicPort(PostgreSqlBuilder.PostgreSqlPort));
        }
    }

    /// <summary>Stops the server, as a crash or a restart does: every connection drops. The data stays.</summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the server is stopped.</returns>
    public Task StopServerAsync(CancellationToken cancellationToken = default) =>
        EnsureStarted()._container.StopAsync(cancellationToken);

    /// <summary>Starts the server again after <see cref="StopServerAsync"/>, with its data, and waits until it is ready.</summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the server accepts connections.</returns>
    public Task StartServerAsync(CancellationToken cancellationToken = default) =>
        EnsureStarted()._container.StartAsync(cancellationToken);

    /// <inheritdoc />
    public virtual async ValueTask InitializeAsync()
    {
        if (!DockerAvailability.ShouldRun)
        {
            return;
        }

        await _container.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        _started = true;
    }

    /// <summary>
    /// Creates an empty database with a unique name, for example <c>orders_tests_3f2a9c1d</c>.
    /// </summary>
    /// <param name="prefix">A readable prefix, usually the test class name. Lower-cased and truncated.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The new database.</returns>
    public async Task<PostgresDatabase> CreateDatabaseAsync(string prefix = "test", CancellationToken cancellationToken = default)
    {
        var name = DatabaseName(prefix);
        var connection = new NpgsqlConnection(ServerConnectionString);
        await using (connection.ConfigureAwait(false))
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            var command = new NpgsqlCommand($"CREATE DATABASE \"{name}\"", connection);
            await using (command.ConfigureAwait(false))
            {
                await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        var connectionString = new NpgsqlConnectionStringBuilder(ServerConnectionString) { Database = name }.ConnectionString;
        return new PostgresDatabase(name, connectionString);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await DisposeAsyncCore().ConfigureAwait(false);
        GC.SuppressFinalize(this);
    }

    /// <summary>Stops and removes the container.</summary>
    /// <returns>A task that completes when the container is gone.</returns>
    protected virtual async ValueTask DisposeAsyncCore()
    {
        await _container.DisposeAsync().ConfigureAwait(false);
    }

    private static string DatabaseName(string prefix)
    {
        var cleaned = new string([.. prefix.ToLowerInvariant().Where(c => char.IsAsciiLetterOrDigit(c) || c == '_')]);
        if (cleaned.Length == 0 || !char.IsAsciiLetter(cleaned[0]))
        {
            cleaned = "db_" + cleaned;
        }

        // PostgreSQL identifiers are at most 63 bytes: keep room for "_" and 8 hex characters.
        var suffix = Guid.NewGuid().ToString("N")[..8];
        return string.Create(CultureInfo.InvariantCulture, $"{cleaned[..Math.Min(cleaned.Length, 50)]}_{suffix}");
    }

    private PostgresFixture EnsureStarted() =>
        _started
            ? this
            : throw new InvalidOperationException(
                "The PostgreSQL container is not running. Mark Docker-dependent tests with [IntegrationFact] or "
                + "[IntegrationTheory] so they are skipped when Docker is not available. " + DockerAvailability.SkipReason);
}

/// <summary>A database created by <see cref="PostgresFixture.CreateDatabaseAsync"/>.</summary>
/// <param name="Name">The database name.</param>
/// <param name="ConnectionString">A connection string for the database, as the superuser.</param>
public sealed record PostgresDatabase(string Name, string ConnectionString)
{
    /// <summary>Opens a connection to the database.</summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>An open connection. The caller disposes it.</returns>
    public async Task<NpgsqlConnection> OpenConnectionAsync(CancellationToken cancellationToken = default)
    {
        var connection = new NpgsqlConnection(ConnectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <inheritdoc />
    public override string ToString() => Name; // never print the connection string
}
