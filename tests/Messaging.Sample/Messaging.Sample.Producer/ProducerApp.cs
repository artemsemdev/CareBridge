using CareBridge.BuildingBlocks.Data;
using CareBridge.BuildingBlocks.Data.Migrations;
using CareBridge.BuildingBlocks.Messaging;
using CareBridge.BuildingBlocks.Messaging.Storage;
using Messaging.Sample.Contracts;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Messaging.Sample.Producer;

/// <summary>A request to register an intake.</summary>
/// <param name="ReferenceCode">A synthetic, unique reference (at most 64 characters).</param>
/// <param name="FollowUpAfterSeconds">Schedule a follow-up this many seconds after registration.</param>
public sealed record RegisterIntake(string ReferenceCode, int? FollowUpAfterSeconds = null);

/// <summary>A registered intake.</summary>
/// <param name="Id">The id.</param>
/// <param name="ReferenceCode">The reference.</param>
/// <param name="RegisteredAt">When it was registered.</param>
public sealed record IntakeResponse(Guid Id, string ReferenceCode, DateTimeOffset RegisteredAt);

/// <summary>Builds the producer API and its migrator. Tests call these with extra configuration.</summary>
public static class ProducerApp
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
        builder.AddCareBridgeMessaging<ProducerDbContext>(SampleContexts.Producer, ProducerDbContext.ConnectionName, messaging => messaging
            .Publish<IntakeRegistered>()
            .Publish<IntakeFollowUpDue>());

        var app = builder.Build();
        app.MapDefaultEndpoints();

        app.MapPost("/intakes", async (
            RegisterIntake request,
            ProducerDbContext db,
            IIntegrationEventPublisher events,
            IUnitOfWork unitOfWork,
            TimeProvider clock,
            CancellationToken cancellationToken) =>
        {
            if (string.IsNullOrWhiteSpace(request.ReferenceCode) || request.ReferenceCode.Length > 64)
            {
                return Results.Problem("The reference code is required (at most 64 characters).", statusCode: StatusCodes.Status400BadRequest);
            }

            var intake = new Intake { Id = Guid.CreateVersion7(), ReferenceCode = request.ReferenceCode, RegisteredAt = clock.GetUtcNow() };
            db.Intakes.Add(intake);

            // Staged in the outbox: written by the same transaction as the intake row.
            await events.PublishAsync(new IntakeRegistered(intake.Id, intake.ReferenceCode, intake.RegisteredAt), cancellationToken);
            if (request.FollowUpAfterSeconds is { } seconds)
            {
                var dueAt = intake.RegisteredAt.AddSeconds(seconds);
                await events.ScheduleAsync(new IntakeFollowUpDue(intake.Id, dueAt), dueAt, cancellationToken);
            }

            try
            {
                await unitOfWork.CommitAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                // The transaction rolled back: neither the intake nor its events exist.
                return Results.Problem($"The intake '{request.ReferenceCode}' already exists.", statusCode: StatusCodes.Status409Conflict);
            }

            return Results.Created($"/intakes/{intake.Id}", new IntakeResponse(intake.Id, intake.ReferenceCode, intake.RegisteredAt));
        });

        return app;
    }

    /// <summary>
    /// Registers the producer's migration worker: the EF Core migrations, then Wolverine's message store. The migrator's
    /// <c>Program.cs</c> calls this, and so do the tests.
    /// </summary>
    /// <param name="builder">The migrator's host builder.</param>
    public static void AddProducerMigration(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.AddCareBridgeDbContext<ProducerDbContext>(ProducerDbContext.ConnectionName);
        builder.AddMigrationWorker<ProducerDbContext>()
            .AddMessageStore();
    }
}
