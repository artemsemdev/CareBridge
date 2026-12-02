using CareBridge.BuildingBlocks.Data;
using CareBridge.BuildingBlocks.Data.Auditing;
using Data.Sample.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace BuildingBlocks.Data.Tests.Infrastructure;

/// <summary>
/// Builds (but does not run) a host that registers <see cref="SampleDbContext"/> exactly as a service does, through
/// <see cref="CareBridgeDataExtensions.AddCareBridgeDbContext{TContext}"/>, against a test database.
/// </summary>
internal static class SampleHost
{
    public static IHost Build(string connectionString, TimeProvider? timeProvider = null, IAuditActorAccessor? actor = null)
    {
        var builder = CreateBuilder(connectionString);

        if (timeProvider is not null)
        {
            builder.Services.AddSingleton(timeProvider);
        }

        if (actor is not null)
        {
            builder.Services.AddSingleton(actor);
        }

        builder.AddCareBridgeDbContext<SampleDbContext>(SampleDbContext.ConnectionName);
        return builder.Build();
    }

    public static HostApplicationBuilder CreateBuilder(string connectionString)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            DisableDefaults = true,
            EnvironmentName = Environments.Development,
        });

        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"ConnectionStrings:{SampleDbContext.ConnectionName}"] = connectionString,
        });

        return builder;
    }

    /// <summary>Creates a scope and resolves a context from it; dispose the scope when done.</summary>
    public static (AsyncServiceScope Scope, SampleDbContext Context) CreateContext(this IHost host)
    {
        var scope = host.Services.CreateAsyncScope();
        return (scope, scope.ServiceProvider.GetRequiredService<SampleDbContext>());
    }

    /// <summary>Creates the sample schema by applying the real migrations.</summary>
    public static async Task MigrateAsync(this IHost host)
    {
        var (scope, context) = host.CreateContext();
        await using (scope)
        {
            await context.Database.MigrateAsync(TestContext.Current.CancellationToken);
        }
    }
}

/// <summary>A settable <see cref="IAuditActorAccessor"/>.</summary>
internal sealed class TestActor : IAuditActorAccessor
{
    public string? CurrentActor { get; set; }
}
