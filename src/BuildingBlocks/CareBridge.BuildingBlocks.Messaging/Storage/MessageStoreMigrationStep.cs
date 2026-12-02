using Azure.Core;
using CareBridge.BuildingBlocks.Data.Entra;
using CareBridge.BuildingBlocks.Data.Migrations;
using JasperFx;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Wolverine;
using Wolverine.Persistence.Durability;
using Wolverine.Postgresql;

namespace CareBridge.BuildingBlocks.Messaging.Storage;

/// <summary>
/// Creates or upgrades Wolverine's message store (outbox, inbox, scheduled messages, nodes and dead letters) in the
/// context's database, as a step of the context's migration worker. It runs after the EF Core migrations, so the
/// context's own tables and Wolverine's are both in place before the context's API starts (<c>WaitForCompletion</c>).
/// </summary>
/// <remarks>
/// Wolverine's own schema migration (Weasel) is used, through <see cref="IMessageStoreAdmin.MigrateAsync(AutoCreate?)"/>
/// on a Wolverine host that is built but never started: no transport, no handlers, no durability agents. It is
/// idempotent. The API runs with <c>AutoBuildMessageStorageOnStartup = None</c>, so it never changes the schema.
/// The step connects like the context does (<see cref="CareBridgeNpgsqlAuthentication"/>): with the connection string's
/// password locally, with the migrator's managed identity in Azure (#60).
/// </remarks>
/// <typeparam name="TContext">The context whose database holds the message store.</typeparam>
/// <param name="settings">The schema to create the tables in.</param>
/// <param name="services">The host's services, for its <see cref="TokenCredential"/> in Azure.</param>
/// <param name="logger">The logger.</param>
internal sealed partial class MessageStoreMigrationStep<TContext>(
    MessageStoreMigrationSettings<TContext> settings,
    IServiceProvider services,
    ILogger<MessageStoreMigrationStep<TContext>> logger)
    : IMigrationStep<TContext>
    where TContext : DbContext
{
    public async Task MigrateAsync(TContext context, CancellationToken cancellationToken)
    {
        var connectionString = context.Database.GetConnectionString()
            ?? throw new InvalidOperationException($"{typeof(TContext).Name} has no connection string.");

        await using var dataSource = CareBridgeNpgsqlAuthentication.CreateDataSource(connectionString, services.GetRequiredService<TokenCredential>);

        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            DisableDefaults = true,
            ApplicationName = typeof(TContext).Assembly.GetName().Name,
        });
        builder.UseWolverine(options =>
        {
            options.ServiceName = $"{typeof(TContext).Name}-message-store-migration";
            options.ApplicationAssembly = typeof(TContext).Assembly;
            options.Discovery.DisableConventionalDiscovery();
            options.PersistMessagesWithPostgresql(dataSource, settings.Schema);
            options.AutoBuildMessageStorageOnStartup = AutoCreate.None;
        });

        using var host = builder.Build();
        var store = host.Services.GetRequiredService<IMessageStore>();

        cancellationToken.ThrowIfCancellationRequested();
        await store.Admin.MigrateAsync(AutoCreate.CreateOrUpdate).ConfigureAwait(false);

        LogMigrated(typeof(TContext).Name, settings.Schema);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Context}: Wolverine message store in schema {Schema} is up to date")]
    private partial void LogMigrated(string context, string schema);
}

/// <summary>The settings of <see cref="MessageStoreMigrationStep{TContext}"/>.</summary>
/// <typeparam name="TContext">The context.</typeparam>
/// <param name="Schema">The schema of Wolverine's tables.</param>
internal sealed record MessageStoreMigrationSettings<TContext>(string Schema)
    where TContext : DbContext;

/// <summary>Adds the Wolverine message store to a context's migration worker.</summary>
public static class MessageStoreMigrationWorkerBuilderExtensions
{
    /// <summary>
    /// Creates or upgrades Wolverine's envelope tables in the context's database after its EF Core migrations. Call it
    /// in the migrator of every context that uses messaging:
    /// <code>
    /// builder.AddCareBridgeDbContext&lt;MonitoringDbContext&gt;("monitoring-db");
    /// builder.AddMigrationWorker&lt;MonitoringDbContext&gt;()
    ///     .AddMessageStore();
    /// </code>
    /// </summary>
    /// <typeparam name="TContext">The context.</typeparam>
    /// <param name="worker">The migration worker builder.</param>
    /// <param name="schema">The schema of Wolverine's tables; must match <see cref="CareBridgeMessagingOptions.Schema"/>.</param>
    /// <returns>The same builder, for chaining.</returns>
    public static MigrationWorkerBuilder<TContext> AddMessageStore<TContext>(
        this MigrationWorkerBuilder<TContext> worker,
        string schema = CareBridgeMessagingOptions.DefaultSchema)
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(worker);
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);

        worker.Services.AddSingleton(new MessageStoreMigrationSettings<TContext>(schema));
        return worker.AddMigrationStep<MessageStoreMigrationStep<TContext>>();
    }
}
