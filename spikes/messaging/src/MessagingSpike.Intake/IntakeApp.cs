using MessagingSpike.Contracts;
using MessagingSpike.Messaging;
using MessagingSpike.ServiceDefaults;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace MessagingSpike.Intake;

public sealed record RegisterIntake(string Reference, int? FollowUpAfterSeconds);

public sealed record IntakeResponse(Guid Id, string Reference, DateTimeOffset RegisteredAt);

/// <summary>Builds the intake API. Tests call this with extra configuration.</summary>
public static class IntakeApp
{
    public const string ContextName = "intake";

    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(args);
        configure?.Invoke(builder);

        builder.AddServiceDefaults();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.AddIntegrationMessaging<IntakeDbContext>(
            ContextName,
            databaseConnectionName: "intakedb",
            configureDbContext: (options, cs) => options.UseNpgsql(cs),
            configureRouting: opts =>
            {
                opts.PublishIntegrationEvent<IntakeRegistered>();
                opts.PublishIntegrationEvent<IntakeFollowUpDue>();
            },
            businessSchemaDdl: """
                CREATE SCHEMA IF NOT EXISTS intake;
                CREATE TABLE IF NOT EXISTS intake.intakes (
                    "Id" uuid PRIMARY KEY,
                    "Reference" varchar(64) NOT NULL,
                    "RegisteredAt" timestamptz NOT NULL);
                CREATE UNIQUE INDEX IF NOT EXISTS "IX_intakes_Reference" ON intake.intakes ("Reference");
                """);

        var app = builder.Build();
        app.MapDefaultEndpoints();

        app.MapPost("/intakes", async (
            RegisterIntake request,
            IntakeDbContext db,
            IIntegrationEventPublisher events,
            IUnitOfWork unitOfWork,
            TimeProvider clock,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.Reference) || request.Reference.Length > 64)
            {
                return Results.Problem("Reference is required (max 64 characters).", statusCode: StatusCodes.Status400BadRequest);
            }

            var intake = new Intake { Id = Guid.CreateVersion7(), Reference = request.Reference, RegisteredAt = clock.GetUtcNow() };
            db.Intakes.Add(intake);

            // Staged in the outbox; written in the same transaction as the intake row.
            await events.PublishAsync(new IntakeRegistered(intake.Id, intake.Reference, intake.RegisteredAt), ct);
            if (request.FollowUpAfterSeconds is { } seconds)
            {
                var dueAt = intake.RegisteredAt.AddSeconds(seconds);
                await events.ScheduleAsync(new IntakeFollowUpDue(intake.Id, dueAt), dueAt, ct);
            }

            try
            {
                await unitOfWork.CommitAsync(ct);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                // The transaction rolled back: neither the intake nor its events exist.
                return Results.Problem($"Intake '{request.Reference}' already exists.", statusCode: StatusCodes.Status409Conflict);
            }

            return Results.Created($"/intakes/{intake.Id}", new IntakeResponse(intake.Id, intake.Reference, intake.RegisteredAt));
        });

        app.MapGet("/intakes/{id:guid}", async (Guid id, IntakeDbContext db, CancellationToken ct) =>
            await db.Intakes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) is { } i
                ? Results.Ok(new IntakeResponse(i.Id, i.Reference, i.RegisteredAt))
                : Results.NotFound());

        return app;
    }
}
