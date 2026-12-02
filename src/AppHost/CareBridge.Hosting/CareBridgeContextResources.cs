using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Azure;
using Aspire.Hosting.Dotnet;

namespace CareBridge.Hosting;

/// <summary>The AppHost resources of one bounded context, as added by <see cref="CareBridgeHostingExtensions.AddCareBridgeContext"/>.</summary>
/// <param name="Database">
/// The context's database on the shared PostgreSQL server, resource <c>{name}-db</c>: a database in the local container
/// when the AppHost runs, a Flexible Server database when it is published.
/// </param>
/// <param name="Migrator">The run-to-completion migration worker, resource <c>{name}-migrator</c>.</param>
/// <param name="Api">The context's API, resource <c>{name}</c> (also its service discovery name).</param>
public sealed record CareBridgeContextResources(
    IResourceBuilder<AzurePostgresFlexibleServerDatabaseResource> Database,
    IResourceBuilder<DotnetProjectResource> Migrator,
    IResourceBuilder<DotnetProjectResource> Api);
