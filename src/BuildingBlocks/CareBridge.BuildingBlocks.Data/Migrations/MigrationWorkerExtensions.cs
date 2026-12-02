using CareBridge.BuildingBlocks.Data.Seeding;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using OpenTelemetry.Trace;

namespace CareBridge.BuildingBlocks.Data.Migrations;

/// <summary>
/// Turns a generic host into a context's migration worker. A context's migrator project is a console app with a
/// six-line <c>Program.cs</c>:
/// <code>
/// var builder = Host.CreateApplicationBuilder(args);
/// builder.AddServiceDefaults();                                    // OpenTelemetry to the Aspire dashboard
/// builder.AddCareBridgeDbContext&lt;CareManagementDbContext&gt;("care-management-db");
/// builder.AddMigrationWorker&lt;CareManagementDbContext&gt;();          // .AddSeeder&lt;MySeeder&gt;() for seed data
///
/// return await builder.Build().RunMigrationWorkerAsync();
/// </code>
/// </summary>
public static class MigrationWorkerExtensions
{
    /// <summary>
    /// Adds a hosted <c>MigrationWorker</c> for <typeparamref name="TContext"/> that applies its migrations, runs its
    /// seeders (a <see cref="NoOpSeeder{TContext}"/> by default) and then stops the host. Also registers the
    /// worker's <see cref="MigrationTelemetry.ActivitySourceName"/> trace source with OpenTelemetry.
    /// </summary>
    /// <typeparam name="TContext">The context to migrate, registered with <see cref="CareBridgeDataExtensions.AddCareBridgeDbContext{TContext}"/>.</typeparam>
    /// <param name="builder">The host builder.</param>
    /// <returns>A builder for adding seeders.</returns>
    public static MigrationWorkerBuilder<TContext> AddMigrationWorker<TContext>(this IHostApplicationBuilder builder)
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(builder);

        var outcome = builder.Services
            .Where(descriptor => descriptor.ServiceType == typeof(MigrationOutcome))
            .Select(descriptor => descriptor.ImplementationInstance)
            .OfType<MigrationOutcome>()
            .FirstOrDefault();
        if (outcome is null)
        {
            outcome = new MigrationOutcome();
            builder.Services.AddSingleton(outcome);
        }

        outcome.Expect();

        builder.Services.AddHostedService<MigrationWorker<TContext>>();
        builder.Services.TryAddEnumerable(ServiceDescriptor.Scoped<ISeeder<TContext>, NoOpSeeder<TContext>>());
        builder.Services.AddOpenTelemetry().WithTracing(tracing => tracing.AddSource(MigrationTelemetry.ActivitySourceName));

        return new MigrationWorkerBuilder<TContext>(builder.Services);
    }

    /// <summary>
    /// Runs the host until the migration workers have finished, then returns the exit code for the process:
    /// 0 when every worker succeeded, 1 otherwise. Return it from <c>Program.cs</c> so that the Aspire AppHost
    /// (<c>WaitForCompletion</c>) and Container Apps jobs see the result.
    /// </summary>
    /// <param name="host">A host built with <see cref="AddMigrationWorker{TContext}"/>.</param>
    /// <param name="cancellationToken">Stops the host early; the run then counts as failed.</param>
    /// <returns>The process exit code.</returns>
    public static async Task<int> RunMigrationWorkerAsync(this IHost host, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(host);

        // Resolve before running: RunAsync disposes the host, and with it the service provider.
        var outcome = host.Services.GetRequiredService<MigrationOutcome>();

        await host.RunAsync(cancellationToken);

        return outcome.ExitCode;
    }
}
