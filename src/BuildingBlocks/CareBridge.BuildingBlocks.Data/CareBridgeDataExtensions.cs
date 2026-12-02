using System.Text.RegularExpressions;
using Aspire.Npgsql.EntityFrameworkCore.PostgreSQL;
using Azure.Core;
using CareBridge.BuildingBlocks.Data.Auditing;
using CareBridge.BuildingBlocks.Data.Entra;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace CareBridge.BuildingBlocks.Data;

/// <summary>Registers a bounded context's <see cref="DbContext"/> with the CareBridge data conventions.</summary>
public static partial class CareBridgeDataExtensions
{
    /// <summary>
    /// Registers <typeparamref name="TContext"/> for the PostgreSQL database whose connection string is
    /// <c>ConnectionStrings:{connectionName}</c>, then enriches it with the Aspire Npgsql EF Core integration
    /// (retries, health check, logging, OpenTelemetry traces and metrics).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The context is registered with <c>AddDbContext</c> (scoped, not pooled) and configured with
    /// <see cref="CareBridgeNpgsqlOptionsExtensions.UseCareBridgeNpgsql"/> and the
    /// <see cref="AuditingSaveChangesInterceptor"/>. A scoped registration lets the interceptor use scoped services
    /// such as <see cref="IAuditActorAccessor"/>. <c>EnrichNpgsqlDbContext</c> then adds what
    /// <c>AddNpgsqlDbContext</c> would add, without taking over the registration.
    /// </para>
    /// <para>
    /// The connection string decides how the context signs in (<see cref="CareBridgeNpgsqlAuthentication"/>, #60): with its
    /// password locally, with the app's managed identity (a Microsoft Entra token, the host's
    /// <see cref="TokenCredential"/>) when it has none, as in Azure.
    /// </para>
    /// <para>
    /// The model conventions (enums as strings, UTC <see cref="DateTimeOffset"/>, <c>xmin</c> concurrency and audit
    /// columns) are not options: the context applies them in <c>OnModelCreating</c> with
    /// <see cref="CareBridgeModelBuilderExtensions.ApplyCareBridgeConventions"/>.
    /// </para>
    /// </remarks>
    /// <typeparam name="TContext">The context's <see cref="DbContext"/>.</typeparam>
    /// <param name="builder">The host builder.</param>
    /// <param name="connectionName">
    /// The connection name: the name of the database resource in the AppHost, for example
    /// <c>care-management-db</c>.
    /// </param>
    /// <param name="configureSettings">Optional changes to the Aspire integration settings.</param>
    /// <param name="configureDbContextOptions">Optional extra EF Core options, applied after the CareBridge ones.</param>
    /// <returns>The same host builder, for chaining.</returns>
    public static IHostApplicationBuilder AddCareBridgeDbContext<TContext>(
        this IHostApplicationBuilder builder,
        string connectionName,
        Action<NpgsqlEntityFrameworkCorePostgreSQLSettings>? configureSettings = null,
        Action<DbContextOptionsBuilder>? configureDbContextOptions = null)
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionName);

        builder.Services.TryAddSingleton(TimeProvider.System);
        builder.Services.TryAddScoped<AuditingSaveChangesInterceptor>();
        builder.Services.TryAddCareBridgeAzureCredential();

        var configuration = builder.Configuration;
        builder.Services.AddDbContext<TContext>((services, options) =>
        {
            options
                .UseCareBridgeNpgsql(GetConnectionString(configuration, connectionName), services.GetRequiredService<TokenCredential>)
                .AddInterceptors(services.GetRequiredService<AuditingSaveChangesInterceptor>());
            configureDbContextOptions?.Invoke(options);
        });

        builder.EnrichNpgsqlDbContext<TContext>(configureSettings);

        return builder;
    }

    /// <summary>
    /// Reads the connection string <c>ConnectionStrings:{connectionName}</c> exactly as
    /// <see cref="AddCareBridgeDbContext{TContext}"/> does, for other components that connect to the same database,
    /// such as the messaging building block's message store (#39).
    /// </summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="connectionName">The connection name, for example <c>care-management-db</c>.</param>
    /// <returns>The connection string.</returns>
    /// <exception cref="InvalidOperationException">The connection string is missing.</exception>
    public static string GetCareBridgeConnectionString(this IConfiguration configuration, string connectionName)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionName);

        return GetConnectionString(configuration, connectionName);
    }

    /// <summary>
    /// Reads <c>ConnectionStrings:{connectionName}</c>. Aspire also injects a portable alias for names that are not
    /// valid in environment variables (<c>care-management-db</c> becomes <c>care_management_db</c>), which is tried
    /// second.
    /// </summary>
    internal static string GetConnectionString(IConfiguration configuration, string connectionName)
    {
        var connectionString = configuration.GetConnectionString(connectionName);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            connectionString = configuration.GetConnectionString(NonPortableCharacters().Replace(connectionName, "_"));
        }

        return string.IsNullOrWhiteSpace(connectionString)
            ? throw new InvalidOperationException(
                $"The connection string 'ConnectionStrings:{connectionName}' is missing. Reference the database from "
                + "the AppHost (AddCareBridgeContext) or set it in configuration.")
            : connectionString;
    }

    [GeneratedRegex("[^A-Za-z0-9_]")]
    private static partial Regex NonPortableCharacters();
}
