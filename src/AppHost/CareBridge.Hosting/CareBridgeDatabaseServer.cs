using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Azure;

namespace CareBridge.Hosting;

/// <summary>
/// The shared PostgreSQL server that every context and the BFF keep their own database on (ADR-015), in the form of the
/// AppHost's target: <see cref="CareBridgeFlexibleServer"/> (a container in run mode, an Azure Database for PostgreSQL
/// Flexible Server in Azure) or <see cref="CareBridgeExternalPostgres"/> (a server outside the Helm chart, for the
/// Kubernetes target, #116).
/// </summary>
public interface ICareBridgeDatabaseServer
{
    /// <summary>Adds a database on the server.</summary>
    /// <param name="name">The resource name, which is also the connection name, for example <c>care-management-db</c>.</param>
    /// <param name="databaseName">The PostgreSQL database name, for example <c>care_management</c>.</param>
    /// <returns>The database.</returns>
    IResourceBuilder<IResourceWithConnectionString> AddDatabase(string name, string databaseName);

    /// <summary>
    /// A connection string for one database as another login than the owner's: the audit API's append-only runtime login
    /// (docs/architecture/audit-log.md).
    /// </summary>
    /// <param name="databaseName">The PostgreSQL database name.</param>
    /// <param name="userName">The login.</param>
    /// <param name="password">Its password, a secret parameter.</param>
    /// <returns>The connection string.</returns>
    ReferenceExpression ConnectionStringFor(string databaseName, string userName, IResourceBuilder<ParameterResource> password);
}

/// <summary>
/// The server added by <see cref="CareBridgeHostingExtensions.AddCareBridgePostgres"/>: a <c>postgres:18</c> container
/// when the AppHost runs, an Azure Database for PostgreSQL Flexible Server when it is published to Azure.
/// </summary>
/// <param name="Server">The Azure resource (in run mode it runs as a container).</param>
public sealed record CareBridgeFlexibleServer(IResourceBuilder<AzurePostgresFlexibleServerResource> Server) : ICareBridgeDatabaseServer
{
    /// <inheritdoc />
    public IResourceBuilder<IResourceWithConnectionString> AddDatabase(string name, string databaseName) => Server.AddDatabase(name, databaseName);

    /// <inheritdoc />
    public ReferenceExpression ConnectionStringFor(string databaseName, string userName, IResourceBuilder<ParameterResource> password)
    {
        var server = Server.Resource;
        return ReferenceExpression.Create($"Host={server.Host};Port={server.Port};Username={userName};Password={password};Database={databaseName}");
    }
}

/// <summary>
/// A PostgreSQL server that is not part of the application (#116): the Kubernetes target's Helm chart connects to it, and
/// the cluster provides it (on kind, the CI job installs one; on AKS, an Azure Database for PostgreSQL Flexible Server).
/// It listens on PostgreSQL's default port, 5432, as Azure Database for PostgreSQL does. Its host, user name and password
/// are parameters, so they become values of the chart; the password is a secret value.
/// The migrators create their databases on first run (EF Core's migration creates a missing database).
/// </summary>
/// <param name="Host">The host name, parameter <c>postgres-host</c>.</param>
/// <param name="UserName">The login the services and migrators use, parameter <c>postgres-username</c>.</param>
/// <param name="Password">Its password, secret parameter <c>postgres-password</c>.</param>
public sealed record CareBridgeExternalPostgres(
    IResourceBuilder<ParameterResource> Host,
    IResourceBuilder<ParameterResource> UserName,
    IResourceBuilder<ParameterResource> Password) : ICareBridgeDatabaseServer
{
    /// <inheritdoc />
    public IResourceBuilder<IResourceWithConnectionString> AddDatabase(string name, string databaseName) =>
        Host.ApplicationBuilder.AddConnectionString(name, ConnectionStringFor(databaseName, UserName, Password));

    /// <inheritdoc />
    public ReferenceExpression ConnectionStringFor(string databaseName, string userName, IResourceBuilder<ParameterResource> password) =>
        ReferenceExpression.Create($"Host={Host};Port=5432;Username={userName};Password={password};Database={databaseName}");

    private ReferenceExpression ConnectionStringFor(string databaseName, IResourceBuilder<ParameterResource> userName, IResourceBuilder<ParameterResource> password) =>
        ReferenceExpression.Create($"Host={Host};Port=5432;Username={userName};Password={password};Database={databaseName}");
}
