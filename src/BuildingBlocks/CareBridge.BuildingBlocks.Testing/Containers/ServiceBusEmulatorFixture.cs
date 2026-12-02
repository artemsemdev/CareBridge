using System.Runtime.InteropServices;
using Azure.Messaging.ServiceBus;
using CareBridge.BuildingBlocks.Testing.Categories;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Networks;
using Testcontainers.MsSql;
using Testcontainers.ServiceBus;

namespace CareBridge.BuildingBlocks.Testing.Containers;

/// <summary>
/// The Azure Service Bus emulator and the SQL Server it keeps its state in, as Testcontainers on a private
/// network (ADR-016). The topology comes from <see cref="CreateConfig"/>; override it in a derived fixture to
/// declare the queues, topics and subscriptions a suite needs.
/// </summary>
/// <remarks>
/// <para>
/// <b>Apple Silicon:</b> SQL Server 2022 images are amd64-only and crash under Docker Desktop's QEMU emulation
/// unless Rosetta is enabled. On arm64 hosts the fixture therefore uses Azure SQL Edge, which has a native arm64
/// image (messaging spike finding F-1, <c>spikes/messaging/README.md</c>). Set
/// <c>CAREBRIDGE_EMULATOR_SQL_IMAGE</c> to force an image. CI runs on x64 and uses SQL Server.
/// </para>
/// <para>
/// The SQL password is generated per run. Start-up takes 10 to 30 seconds, so share one fixture per assembly
/// (<c>[assembly: AssemblyFixture(...)]</c>) and isolate tests with unique message IDs or correlation IDs.
/// </para>
/// </remarks>
public class ServiceBusEmulatorFixture : IAsyncLifetime
{
    /// <summary>The emulator image (multi-arch).</summary>
    public const string EmulatorImage = "mcr.microsoft.com/azure-messaging/servicebus-emulator:2.0.1";

    /// <summary>The SQL Server image the emulator uses on x64 hosts.</summary>
    public const string SqlServerImage = "mcr.microsoft.com/mssql/server:2022-CU14-ubuntu-22.04";

    /// <summary>The SQL image used on arm64 hosts (native arm64).</summary>
    public const string SqlEdgeImage = "mcr.microsoft.com/azure-sql-edge:latest";

    /// <summary>The environment variable that overrides the SQL image.</summary>
    public const string SqlImageVariable = "CAREBRIDGE_EMULATOR_SQL_IMAGE";

    /// <summary>The default test queue declared by <see cref="CreateConfig"/>.</summary>
    public const string DefaultQueue = "test-queue";

    /// <summary>The default test topic declared by <see cref="CreateConfig"/>.</summary>
    public const string DefaultTopic = "test-topic";

    /// <summary>The default subscription on <see cref="DefaultTopic"/>.</summary>
    public const string DefaultSubscription = "test-subscription";

    private const string SqlNetworkAlias = "emulator-sql";

    private INetwork? _network;
    private MsSqlContainer? _sql;
    private ServiceBusContainer? _emulator;
    private string? _configPath;
    private ServiceBusClient? _client;

    /// <summary>Gets the SQL image the emulator uses on this host.</summary>
    public static string SqlImage =>
        Environment.GetEnvironmentVariable(SqlImageVariable)
        ?? (RuntimeInformation.OSArchitecture == Architecture.Arm64 ? SqlEdgeImage : SqlServerImage);

    /// <summary>Gets the emulator connection string (<c>UseDevelopmentEmulator=true</c>).</summary>
    public string ConnectionString => Started()._emulator!.GetConnectionString();

    /// <summary>Gets a client connected to the emulator, shared by the tests and disposed with the fixture.</summary>
    public ServiceBusClient Client => Started()._client!;

    /// <inheritdoc />
    public virtual async ValueTask InitializeAsync()
    {
        if (!DockerAvailability.ShouldRun)
        {
            return;
        }

        var sqlPassword = GeneratedSecret.Create("Sb");
        _configPath = CreateConfig().WriteToTempFile();
        _network = new NetworkBuilder().Build();
        _sql = new MsSqlBuilder(SqlImage)
            .WithPassword(sqlPassword)
            .WithNetwork(_network)
            .WithNetworkAliases(SqlNetworkAlias)

            // Azure SQL Edge has no sqlcmd, so wait for the log line instead of the default sqlcmd probe.
            .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("SQL Server is now ready for client connections"))
            .Build();
        _emulator = new ServiceBusBuilder(EmulatorImage)
            .WithAcceptLicenseAgreement(true)
            .WithConfig(_configPath)
            .WithMsSqlContainer(_network, _sql, SqlNetworkAlias, sqlPassword)
            .Build();

        await _emulator.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        _client = new ServiceBusClient(_emulator.GetConnectionString());
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await DisposeAsyncCore().ConfigureAwait(false);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Declares the emulator topology. The default has <see cref="DefaultQueue"/> and <see cref="DefaultTopic"/>
    /// with <see cref="DefaultSubscription"/>.
    /// </summary>
    /// <returns>The emulator configuration.</returns>
    protected virtual ServiceBusEmulatorConfig CreateConfig() =>
        new ServiceBusEmulatorConfig()
            .WithQueue(DefaultQueue)
            .WithTopic(DefaultTopic, DefaultSubscription);

    /// <summary>Disposes the client and removes the containers, the network and the configuration file.</summary>
    /// <returns>A task that completes when everything is removed.</returns>
    protected virtual async ValueTask DisposeAsyncCore()
    {
        if (_client is not null)
        {
            await _client.DisposeAsync().ConfigureAwait(false);
        }

        if (_emulator is not null)
        {
            await _emulator.DisposeAsync().ConfigureAwait(false);
        }

        if (_sql is not null)
        {
            await _sql.DisposeAsync().ConfigureAwait(false);
        }

        if (_network is not null)
        {
            await _network.DisposeAsync().ConfigureAwait(false);
        }

        if (_configPath is not null)
        {
            File.Delete(_configPath);
        }
    }

    private ServiceBusEmulatorFixture Started() =>
        _emulator is not null && _client is not null
            ? this
            : throw new InvalidOperationException(
                "The Service Bus emulator is not running. Mark Docker-dependent tests with [IntegrationFact] or "
                + "[IntegrationTheory] so they are skipped when Docker is not available. " + DockerAvailability.SkipReason);
}
