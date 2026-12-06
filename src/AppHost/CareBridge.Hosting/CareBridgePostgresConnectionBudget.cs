using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;

namespace CareBridge.Hosting;

/// <summary>
/// The connection budget of the shared PostgreSQL server (#272): every Npgsql pool that connects to it has a
/// <c>Maximum Pool Size</c>, and the largest number of connections all of them can open together fits the server's user
/// connections. docs/decisions/017-azure-container-apps-hosting.md ("Connection budget") has the arithmetic.
/// </summary>
/// <remarks>
/// <para>
/// Every pool is capped through its connection string, so the services need no setting of their own: a context API has
/// two pools on the same connection string, EF Core's and Wolverine's message store (CareBridge.BuildingBlocks.Data and
/// .Messaging), and Npgsql applies the cap to each. A migrator has EF Core's and, while it creates the Wolverine tables,
/// a second one. The BFF has one, EF Core's (sessions and Data Protection keys).
/// </para>
/// <para>
/// The caps apply when the AppHost runs as well, so the performance tests (#91) load the services with the pools they
/// have in Azure. A replica's pools are the same in both places; Azure adds replicas and revisions, which the budget
/// counts.
/// </para>
/// </remarks>
public static class CareBridgePostgresConnectionBudget
{
    /// <summary>
    /// The Flexible Server compute size: Burstable B2s, 2 vCores, 4 GiB. Its default <c>max_connections</c> is
    /// <see cref="MaxConnections"/>. B1ms, the cheaper size, has 50 (35 for users), fewer than the services' pools need
    /// even at one replica each.
    /// </summary>
    public const string ServerSkuName = "Standard_B2s";

    /// <summary>The default <c>max_connections</c> of <see cref="ServerSkuName"/>.</summary>
    public const int MaxConnections = 429;

    /// <summary>
    /// The connections Azure reserves for physical replication and monitoring (<c>reserved_connections</c> plus
    /// <c>superuser_reserved_connections</c>), which users cannot open.
    /// </summary>
    public const int ReservedConnections = 15;

    /// <summary>The connections the services and the operators may open: <see cref="MaxConnections"/> less the reserved ones.</summary>
    public const int UserConnections = MaxConnections - ReservedConnections;

    /// <summary>
    /// The connections kept free for the operators (psql, pg_dump, the portal's query editor), outside every pool.
    /// </summary>
    public const int OperatorConnections = 10;

    /// <summary>
    /// The largest number of replicas of one revision of a context API in Azure. Without it, Container Apps allows 10.
    /// </summary>
    public const int ContextApiMaxReplicas = 2;

    /// <summary>The <c>Maximum Pool Size</c> of each of a context API's two pools (EF Core, Wolverine).</summary>
    public const int ContextApiMaxPoolSize = 7;

    /// <summary>The <c>Maximum Pool Size</c> of the BFF's pool (one replica).</summary>
    public const int BffMaxPoolSize = 20;

    /// <summary>The <c>Maximum Pool Size</c> of each of a migrator's pools. The deployment runs one migration job at a time.</summary>
    public const int MigratorMaxPoolSize = 5;

    /// <summary>The Npgsql connection string keyword this class sets.</summary>
    public const string MaxPoolSizeKeyword = "Maximum Pool Size";

    /// <summary>
    /// Caps the pools that <paramref name="app"/> opens on <paramref name="database"/> at <paramref name="maxPoolSize"/>
    /// connections each. The cap is added to the app's connection string by <see cref="ApplyPostgresPoolCaps"/>, after
    /// every other change to it. An app with several databases (the demo reset, #99) gets one cap per database; a second
    /// cap on the same database replaces the first.
    /// </summary>
    /// <typeparam name="TResource">The app's resource type.</typeparam>
    /// <param name="app">The app (a context API, a migrator or the BFF).</param>
    /// <param name="database">The database it references.</param>
    /// <param name="maxPoolSize">The <c>Maximum Pool Size</c> of each of its pools.</param>
    /// <returns>The app.</returns>
    public static IResourceBuilder<TResource> WithPostgresPoolCap<TResource>(
        this IResourceBuilder<TResource> app,
        IResourceBuilder<IResourceWithConnectionString> database,
        int maxPoolSize)
        where TResource : IResourceWithEnvironment
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(database);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxPoolSize, 1);

        foreach (var previous in app.Resource.Annotations.OfType<PostgresPoolCapAnnotation>()
                     .Where(cap => cap.DatabaseResourceName == database.Resource.Name)
                     .ToList())
        {
            app.Resource.Annotations.Remove(previous);
        }

        return app.WithAnnotation(new PostgresPoolCapAnnotation(database.Resource.Name, maxPoolSize), ResourceAnnotationMutationBehavior.Append);
    }

    /// <summary>
    /// Adds <c>Maximum Pool Size</c> to the connection strings of every app with a <see cref="WithPostgresPoolCap"/>:
    /// <c>ConnectionStrings__{database}</c> and its portable alias (<c>_</c> for <c>-</c>), whatever set them, in run and
    /// publish mode. On the Kubernetes target (#116) only the portable alias is kept, with the value of the original name,
    /// as Aspire's Kubernetes publisher does for an unchanged reference: both would map to the same Helm value, and the
    /// services read either (CareBridgeDataExtensions, BffConnectionPool). Call it once, after every resource has been added and configured: an environment callback added
    /// later would replace the capped connection string.
    /// </summary>
    /// <param name="builder">The AppHost builder.</param>
    /// <returns>The builder.</returns>
    public static IDistributedApplicationBuilder ApplyPostgresPoolCaps(this IDistributedApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        foreach (var app in builder.Resources.OfType<IResourceWithEnvironment>().ToList())
        {
            foreach (var cap in app.Annotations.OfType<PostgresPoolCapAnnotation>().ToList())
            {
                ApplyPoolCap(builder, app, cap);
            }
        }

        return builder;
    }

    /// <summary>Adds the cap to the app's connection strings of one database, both names, after every other change to them.</summary>
    private static void ApplyPoolCap(IDistributedApplicationBuilder builder, IResourceWithEnvironment app, PostgresPoolCapAnnotation cap)
    {
        var original = $"ConnectionStrings__{cap.DatabaseResourceName}";
        var portable = $"ConnectionStrings__{cap.DatabaseResourceName.Replace('-', '_')}";
        string[] names = [original, portable];
        var keepPortableOnly = builder.IsKubernetesTarget();
        builder.CreateResourceBuilder(app).WithEnvironment(context =>
        {
            foreach (var name in names.Distinct(StringComparer.Ordinal))
            {
                if (context.EnvironmentVariables.TryGetValue(name, out var connectionString))
                {
                    context.EnvironmentVariables[name] = WithMaxPoolSize(connectionString, cap.MaxPoolSize);
                }
            }

            if (keepPortableOnly && original != portable && context.EnvironmentVariables.Remove(original, out var value))
            {
                context.EnvironmentVariables[portable] = value;
            }
        });
    }

    /// <summary>The connection string followed by <c>;Maximum Pool Size=n</c>, as an expression Aspire resolves in either mode.</summary>
    private static ReferenceExpression WithMaxPoolSize(object connectionString, int maxPoolSize)
    {
        var expression = new ReferenceExpressionBuilder();
        if (connectionString is string literal)
        {
            expression.AppendLiteral(literal.TrimEnd(';'));
        }
        else
        {
            expression.AppendValueProvider(connectionString);
        }

        expression.AppendLiteral(FormattableString.Invariant($";{MaxPoolSizeKeyword}={maxPoolSize}"));
        return expression.Build();
    }

    /// <summary>The pool cap of an app on one database.</summary>
    /// <param name="DatabaseResourceName">The database resource's name, for example <c>monitoring-db</c>.</param>
    /// <param name="MaxPoolSize">The <c>Maximum Pool Size</c> of each pool.</param>
    public sealed record PostgresPoolCapAnnotation(string DatabaseResourceName, int MaxPoolSize) : IResourceAnnotation;
}
