using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Dotnet;

namespace CareBridge.Hosting;

/// <summary>The AppHost resources of one bounded context, as added by <see cref="CareBridgeHostingExtensions.AddCareBridgeContext"/>.</summary>
/// <param name="Database">The context's database on the shared PostgreSQL server, resource <c>{name}-db</c>.</param>
/// <param name="Migrator">The run-to-completion migration worker, resource <c>{name}-migrator</c>.</param>
/// <param name="Api">The context's API, resource <c>{name}</c> (also its service discovery name).</param>
public sealed record CareBridgeContextResources(
    IResourceBuilder<PostgresDatabaseResource> Database,
    IResourceBuilder<DotnetProjectResource> Migrator,
    IResourceBuilder<DotnetProjectResource> Api);
