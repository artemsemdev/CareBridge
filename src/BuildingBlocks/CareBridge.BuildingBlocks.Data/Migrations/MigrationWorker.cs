using System.Diagnostics;
using CareBridge.BuildingBlocks.Data.Seeding;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CareBridge.BuildingBlocks.Data.Migrations;

/// <summary>
/// Applies the EF Core migrations of <typeparamref name="TContext"/>, runs its <see cref="ISeeder{TContext}"/>s and
/// stops the host. The outcome goes to <see cref="MigrationOutcome"/>, which
/// <see cref="MigrationWorkerExtensions.RunMigrationWorkerAsync"/> turns into the process exit code: 0 on success,
/// 1 on failure. Each run is traced through the <see cref="MigrationTelemetry.ActivitySourceName"/> source, next to
/// the Npgsql command spans that the Aspire integration records.
/// </summary>
/// <typeparam name="TContext">The context to migrate.</typeparam>
internal sealed partial class MigrationWorker<TContext>(
    IServiceScopeFactory scopeFactory,
    MigrationOutcome outcome,
    IHostApplicationLifetime lifetime,
    ILogger<MigrationWorker<TContext>> logger)
    : BackgroundService
    where TContext : DbContext
{
    private static readonly string ContextName = typeof(TContext).Name;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var activity = MigrationTelemetry.Source.StartActivity($"migrate {ContextName}");
        activity?.SetTag("db.system.name", "postgresql");
        activity?.SetTag(MigrationTelemetry.ContextTag, ContextName);

        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<TContext>();

            await MigrateAsync(context, activity, stoppingToken);
            await RunStepsAsync(context, scope.ServiceProvider, stoppingToken);
            await SeedAsync(context, scope.ServiceProvider, stoppingToken);

            activity?.SetStatus(ActivityStatusCode.Ok);
            outcome.ReportSuccess();
            LogSucceeded(ContextName);
        }
        catch (Exception exception)
        {
            // Any failure, cancellation included, ends the run with exit code 1 rather than crashing the host.
            activity?.AddException(exception);
            activity?.SetStatus(ActivityStatusCode.Error, exception.Message);
            outcome.ReportFailure();
            LogFailed(exception, ContextName);
        }
        finally
        {
            if (outcome.IsComplete)
            {
                lifetime.StopApplication();
            }
        }
    }

    private async Task MigrateAsync(TContext context, Activity? activity, CancellationToken cancellationToken)
    {
        var pending = (await context.Database.GetPendingMigrationsAsync(cancellationToken)).ToList();
        activity?.SetTag(MigrationTelemetry.PendingMigrationsTag, pending.Count);

        if (pending.Count == 0)
        {
            LogUpToDate(ContextName);
        }
        else
        {
            LogApplying(ContextName, pending.Count, pending);
        }

        // EF Core takes a database lock while migrating, so concurrent workers cannot apply the same migration twice.
        await context.Database.MigrateAsync(cancellationToken);
    }

    private async Task RunStepsAsync(TContext context, IServiceProvider services, CancellationToken cancellationToken)
    {
        foreach (var step in services.GetServices<IMigrationStep<TContext>>())
        {
            var stepName = step.GetType().Name.Split('`')[0];
            using var activity = MigrationTelemetry.Source.StartActivity($"migrate-step {ContextName}");
            activity?.SetTag(MigrationTelemetry.StepTag, stepName);

            await step.MigrateAsync(context, cancellationToken);

            LogStepApplied(ContextName, stepName);
        }
    }

    private async Task SeedAsync(TContext context, IServiceProvider services, CancellationToken cancellationToken)
    {
        foreach (var seeder in services.GetServices<ISeeder<TContext>>())
        {
            var seederName = seeder.GetType().Name.Split('`')[0];
            using var activity = MigrationTelemetry.Source.StartActivity($"seed {ContextName}");
            activity?.SetTag(MigrationTelemetry.SeederTag, seederName);

            // The Aspire integration enables retries; a retried seeder starts again with an empty change tracker.
            var strategy = context.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(
                async token =>
                {
                    context.ChangeTracker.Clear();
                    await seeder.SeedAsync(context, token);
                },
                cancellationToken);

            LogSeeded(ContextName, seederName);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Context}: the database is up to date")]
    private partial void LogUpToDate(string context);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Context}: applying {Count} migration(s): {Migrations}")]
    private partial void LogApplying(string context, int count, IReadOnlyList<string> migrations);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Context}: migration step {Step} applied")]
    private partial void LogStepApplied(string context, string step);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Context}: seeder {Seeder} finished")]
    private partial void LogSeeded(string context, string seeder);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Context}: migrations and seeding finished")]
    private partial void LogSucceeded(string context);

    [LoggerMessage(Level = LogLevel.Critical, Message = "{Context}: migration failed")]
    private partial void LogFailed(Exception exception, string context);
}
