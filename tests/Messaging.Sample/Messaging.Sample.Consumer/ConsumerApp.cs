using CareBridge.BuildingBlocks.Data;
using CareBridge.BuildingBlocks.Data.Migrations;
using CareBridge.BuildingBlocks.Messaging;
using CareBridge.BuildingBlocks.Messaging.Storage;
using Messaging.Sample.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Messaging.Sample.Consumer;

/// <summary>Builds the consumer API and its migrator. Tests call these with extra configuration.</summary>
public static class ConsumerApp
{
    /// <summary>Builds the API.</summary>
    /// <param name="args">The command-line arguments.</param>
    /// <param name="configure">Extra configuration, applied first (tests set connection strings here).</param>
    /// <returns>The application, not started.</returns>
    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(args);
        configure?.Invoke(builder);

        builder.AddServiceDefaults();
        builder.Services.AddSingleton<AttemptRecorder>();
        builder.AddCareBridgeMessaging<ConsumerDbContext>(SampleContexts.Consumer, ConsumerDbContext.ConnectionName, messaging => messaging
            .Subscribe<IntakeRegistered>()
            .Subscribe<IntakeFollowUpDue>());

        var app = builder.Build();
        app.MapDefaultEndpoints();

        app.MapGet("/handled/{intakeId:guid}", async (Guid intakeId, ConsumerDbContext db, CancellationToken cancellationToken) =>
            await db.HandledEvents
                .AsNoTracking()
                .Where(handled => handled.IntakeId == intakeId)
                .OrderBy(handled => handled.Id)
                .ToListAsync(cancellationToken));

        return app;
    }

    /// <summary>
    /// Registers the consumer's migration worker: the EF Core migrations, then Wolverine's message store. The migrator's
    /// <c>Program.cs</c> calls this, and so do the tests.
    /// </summary>
    /// <param name="builder">The migrator's host builder.</param>
    public static void AddConsumerMigration(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.AddCareBridgeDbContext<ConsumerDbContext>(ConsumerDbContext.ConnectionName);
        builder.AddMigrationWorker<ConsumerDbContext>()
            .AddMessageStore();
    }
}
