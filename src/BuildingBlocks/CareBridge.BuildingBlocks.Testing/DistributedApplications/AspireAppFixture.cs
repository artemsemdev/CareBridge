using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using CareBridge.BuildingBlocks.Testing.Categories;

namespace CareBridge.BuildingBlocks.Testing.DistributedApplications;

/// <summary>
/// Starts an Aspire AppHost once for a set of tests through <see cref="DistributedApplicationTestingBuilder"/>
/// (Aspire.Hosting.Testing) and stops it afterwards. Used for cross-context system tests, messaging flows and
/// resilience scenarios (ADR-019 layers 4 and 15).
/// </summary>
/// <typeparam name="TAppHost">
/// The AppHost entry point: the <c>Projects.&lt;AppHost&gt;</c> type that Aspire generates in a test project that
/// references the AppHost project.
/// </typeparam>
/// <example>
/// <code>
/// public sealed class CareBridgeApp : AspireAppFixture&lt;Projects.CareBridge_AppHost&gt;
/// {
///     protected override IEnumerable&lt;string&gt; ResourcesToWaitFor => ["care-management"];
/// }
///
/// public sealed class CaseFlowTests(CareBridgeApp app) : IClassFixture&lt;CareBridgeApp&gt;
/// {
///     [IntegrationFact]
///     public async Task OpenCase_Returns201()
///     {
///         using var client = app.CreateHttpClient("care-management");
///         ...
///     }
/// }
/// </code>
/// </example>
public class AspireAppFixture<TAppHost> : IAsyncLifetime
    where TAppHost : class
{
    private DistributedApplication? _app;

    /// <summary>Gets the running application.</summary>
    public DistributedApplication App =>
        _app ?? throw new InvalidOperationException(
            "The Aspire application is not running. Mark Docker-dependent tests with [IntegrationFact] or "
            + "[IntegrationTheory] so they are skipped when Docker is not available. " + DockerAvailability.SkipReason);

    /// <summary>Gets the arguments passed to the AppHost, for example <c>--environment Testing</c>.</summary>
    protected virtual string[] Args => [];

    /// <summary>Gets the names of the resources that must be healthy before the first test runs.</summary>
    protected virtual IEnumerable<string> ResourcesToWaitFor => [];

    /// <summary>Gets the maximum time to build, start and wait for the application. The default is 5 minutes.</summary>
    protected virtual TimeSpan StartupTimeout => TimeSpan.FromMinutes(5);

    /// <summary>
    /// Gets a value indicating whether SQL Server sidecar images (the Service Bus emulator's store) are swapped for
    /// Azure SQL Edge on arm64 hosts. The default is <see langword="true"/>; see
    /// <see cref="AspireEmulatorWorkarounds.UseArm64SqlSidecar"/>.
    /// </summary>
    protected virtual bool UseArm64SqlSidecar => true;

    /// <summary>Creates an HTTP client for an endpoint of a resource.</summary>
    /// <param name="resourceName">The resource name in the AppHost.</param>
    /// <param name="endpointName">The endpoint name, or <see langword="null"/> for the default endpoint.</param>
    /// <returns>A client with the base address set. The caller disposes it.</returns>
    public HttpClient CreateHttpClient(string resourceName, string? endpointName = null) =>
        App.CreateHttpClient(resourceName, endpointName);

    /// <summary>Gets the connection string a resource exposes, for example a PostgreSQL database.</summary>
    /// <param name="resourceName">The resource name in the AppHost.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The connection string, or <see langword="null"/> if the resource has none.</returns>
    public ValueTask<string?> GetConnectionStringAsync(string resourceName, CancellationToken cancellationToken = default) =>
        App.GetConnectionStringAsync(resourceName, cancellationToken);

    /// <inheritdoc />
    public virtual async ValueTask InitializeAsync()
    {
        if (!DockerAvailability.ShouldRun)
        {
            return;
        }

        using var startup = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        startup.CancelAfter(StartupTimeout);

        var builder = await CreateBuilderAsync(startup.Token).ConfigureAwait(false);
        if (UseArm64SqlSidecar)
        {
            AspireEmulatorWorkarounds.UseArm64SqlSidecar(builder);
        }

        ConfigureBuilder(builder);

        _app = await builder.BuildAsync(startup.Token).ConfigureAwait(false);
        await _app.StartAsync(startup.Token).ConfigureAwait(false);

        foreach (var resource in ResourcesToWaitFor)
        {
            await _app.ResourceNotifications.WaitForResourceHealthyAsync(resource, startup.Token).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await DisposeAsyncCore().ConfigureAwait(false);
        GC.SuppressFinalize(this);
    }

    /// <summary>Creates the testing builder for <typeparamref name="TAppHost"/>.</summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The builder.</returns>
    protected virtual Task<IDistributedApplicationTestingBuilder> CreateBuilderAsync(CancellationToken cancellationToken) =>
        DistributedApplicationTestingBuilder.CreateAsync<TAppHost>(Args, cancellationToken);

    /// <summary>
    /// Changes the application model before it is built: replace a resource, add configuration or
    /// lower log levels. The default does nothing.
    /// </summary>
    /// <param name="builder">The testing builder.</param>
    protected virtual void ConfigureBuilder(IDistributedApplicationTestingBuilder builder)
    {
    }

    /// <summary>Stops the application and removes the containers it started.</summary>
    /// <returns>A task that completes when the application is stopped.</returns>
    protected virtual async ValueTask DisposeAsyncCore()
    {
        if (_app is not null)
        {
            await _app.DisposeAsync().ConfigureAwait(false);
        }
    }
}
