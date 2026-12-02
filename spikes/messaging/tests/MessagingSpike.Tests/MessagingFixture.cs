using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Http.Json;
using Azure.Messaging.ServiceBus;
using MessagingSpike.Consumer;
using MessagingSpike.Intake;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using System.Runtime.InteropServices;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Networks;
using Npgsql;
using Testcontainers.MsSql;
using Testcontainers.PostgreSql;
using Testcontainers.ServiceBus;

[assembly: AssemblyFixture(typeof(MessagingSpike.Tests.MessagingFixture))]

namespace MessagingSpike.Tests;

/// <summary>
/// Real infrastructure for every test: PostgreSQL 18 and the Azure Service Bus emulator (plus the SQL
/// Server it depends on) in Testcontainers, and the real intake and consumer apps running on Kestrel
/// in this process.
/// </summary>
public sealed class MessagingFixture : IAsyncLifetime
{
    public const string EmulatorImage = "mcr.microsoft.com/azure-messaging/servicebus-emulator:2.0.1";
    public const string PostgresImage = "postgres:18-alpine";
    public const string SqlServerImage = "mcr.microsoft.com/mssql/server:2022-CU14-ubuntu-22.04";
    public const string SqlEdgeImage = "mcr.microsoft.com/azure-sql-edge:latest";

    /// <summary>Retry back-off used by the consumer in tests: 3 retries, doubling.</summary>
    public static readonly int[] RetryDelaysMs = [250, 500, 1000];

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder(PostgresImage).Build();
    private readonly INetwork _network;
    private readonly MsSqlContainer _sql;
    private readonly ServiceBusContainer _serviceBus;

    public MessagingFixture()
    {
        // The emulator keeps its state in SQL Server. SQL Server 2022 images are amd64-only and crash
        // (qemu SIGSEGV) on Apple Silicon unless Docker Desktop's Rosetta emulation is enabled, so on
        // arm64 the fixture uses Azure SQL Edge, which has a native arm64 image. See README "Findings".
        var sqlImage = Environment.GetEnvironmentVariable("SPIKE_EMULATOR_SQL_IMAGE")
            ?? (RuntimeInformation.OSArchitecture == Architecture.Arm64 ? SqlEdgeImage : SqlServerImage);
        var sqlPassword = $"Sb1!{Guid.NewGuid():N}"; // throwaway value generated per test run

        _network = new NetworkBuilder().Build();
        _sql = new MsSqlBuilder(sqlImage)
            .WithPassword(sqlPassword)
            .WithNetwork(_network)
            .WithNetworkAliases("emulator-sql")
            .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("SQL Server is now ready for client connections"))
            .Build();
        _serviceBus = new ServiceBusBuilder(EmulatorImage)
            .WithAcceptLicenseAgreement(true)
            .WithConfig(Path.Combine(AppContext.BaseDirectory, "servicebus-emulator-config.json"))
            .WithMsSqlContainer(_network, _sql, "emulator-sql", sqlPassword)
            .Build();
    }

    public ActivityCollector Activities { get; } = new();

    public WebApplication Intake { get; private set; } = null!;
    public WebApplication Consumer { get; private set; } = null!;
    public HttpClient IntakeClient { get; private set; } = null!;
    public ServiceBusClient Broker { get; private set; } = null!;
    public string BrokerConnectionString => _serviceBus.GetConnectionString();

    public async ValueTask InitializeAsync()
    {
        await Task.WhenAll(_postgres.StartAsync(), _serviceBus.StartAsync());
        await CreateDatabaseAsync("intakedb");
        await CreateDatabaseAsync("consumerdb");

        Consumer = ConsumerApp.Build([], b => ConfigureHost(b, "consumerdb", "consumerdb", BrokerConnectionString));
        await Consumer.StartAsync();

        Intake = StartIntake("intakedb", BrokerConnectionString);
        await Intake.StartAsync();
        IntakeClient = new HttpClient { BaseAddress = new Uri(Intake.Urls.First()) };

        Broker = new ServiceBusClient(BrokerConnectionString);
    }

    public async ValueTask DisposeAsync()
    {
        IntakeClient?.Dispose();
        if (Broker is not null) await Broker.DisposeAsync();
        if (Intake is not null) await Intake.DisposeAsync();
        if (Consumer is not null) await Consumer.DisposeAsync();
        Activities.Dispose();
        await _serviceBus.DisposeAsync();
        await _sql.DisposeAsync();
        await _network.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    public WebApplication StartIntake(string database, string brokerConnectionString, int brokerTryTimeoutSeconds = 30) =>
        IntakeApp.Build([], b => ConfigureHost(b, "intakedb", database, brokerConnectionString, brokerTryTimeoutSeconds));

    public string ConnectionStringFor(string database) =>
        new NpgsqlConnectionStringBuilder(_postgres.GetConnectionString()) { Database = database }.ConnectionString;

    public async Task CreateDatabaseAsync(string database)
    {
        await using var conn = new NpgsqlConnection(_postgres.GetConnectionString());
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand($"CREATE DATABASE \"{database}\"", conn);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task<long> ScalarAsync(string database, string sql, params (string Name, object Value)[] parameters)
    {
        await using var conn = new NpgsqlConnection(ConnectionStringFor(database));
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        foreach (var (name, value) in parameters) cmd.Parameters.AddWithValue(name, value);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync());
    }

    public async Task<List<HandledEvent>> HandledAsync(Guid intakeId)
    {
        await using var scope = Consumer.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ConsumerDbContext>();
        return await db.HandledEvents.AsNoTracking().Where(x => x.IntakeId == intakeId).OrderBy(x => x.Id).ToListAsync();
    }

    public async Task<List<HandledEvent>> HandledByReferenceAsync(string reference)
    {
        await using var scope = Consumer.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ConsumerDbContext>();
        return await db.HandledEvents.AsNoTracking().Where(x => x.Reference == reference).ToListAsync();
    }

    public async Task<IntakeResponse> RegisterAsync(string reference, int? followUpAfterSeconds = null, HttpClient? client = null)
    {
        var response = await (client ?? IntakeClient).PostAsJsonAsync("/intakes", new RegisterIntake(reference, followUpAfterSeconds));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<IntakeResponse>())!;
    }

    /// <summary>Reads (and completes) messages from the test-only "test-tap" subscription until one mentions <paramref name="intakeId"/>.</summary>
    public async Task<ServiceBusReceivedMessage> ReadTapAsync(string topic, Guid intakeId, TimeSpan timeout)
    {
        await using var receiver = Broker.CreateReceiver(topic, "test-tap");
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            var batch = await receiver.ReceiveMessagesAsync(20, TimeSpan.FromSeconds(2));
            ServiceBusReceivedMessage? found = null;
            foreach (var message in batch)
            {
                await receiver.CompleteMessageAsync(message);
                if (found is null && message.Body.ToString().Contains(intakeId.ToString(), StringComparison.OrdinalIgnoreCase))
                {
                    found = message;
                }
            }

            if (found is not null) return found;
        }

        throw new TimeoutException($"No message for intake {intakeId} on {topic}/test-tap.");
    }

    public static async Task<T> EventuallyAsync<T>(Func<Task<T>> probe, Func<T, bool> until, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            var value = await probe();
            if (until(value) || DateTime.UtcNow > deadline) return value;
            await Task.Delay(200);
        }
    }

    private void ConfigureHost(WebApplicationBuilder builder, string connectionName, string database, string brokerConnectionString, int brokerTryTimeoutSeconds = 30)
    {
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"ConnectionStrings:{connectionName}"] = ConnectionStringFor(database),
            ["ConnectionStrings:messaging"] = brokerConnectionString,
            ["Messaging:SingleNode"] = "true",
            ["Messaging:RetryDelaysMs"] = string.Join(',', RetryDelaysMs),
            ["Messaging:BrokerMaxRetries"] = "1",
            ["Messaging:BrokerTryTimeoutSeconds"] = brokerTryTimeoutSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["Logging:LogLevel:Default"] = "Warning",
        });
    }
}

/// <summary>Captures every stopped <see cref="Activity"/> in the process (test, ASP.NET Core, HttpClient, Wolverine).</summary>
public sealed class ActivityCollector : IDisposable
{
    private readonly ActivityListener _listener;

    public ConcurrentQueue<Activity> Stopped { get; } = new();

    public ActivityCollector()
    {
        _listener = new ActivityListener
        {
            ShouldListenTo = _ => true,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = a => Stopped.Enqueue(a),
        };
        ActivitySource.AddActivityListener(_listener);
    }

    public void Dispose() => _listener.Dispose();
}
