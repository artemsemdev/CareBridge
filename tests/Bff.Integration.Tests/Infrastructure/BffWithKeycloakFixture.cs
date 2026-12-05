using System.Net;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Bff.Tests.Infrastructure;
using CareBridge.Bff;
using CareBridge.Bff.Persistence;
using CareBridge.BuildingBlocks.Data;
using CareBridge.BuildingBlocks.Data.Migrations;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Containers;
using CareBridge.BuildingBlocks.Testing.DistributedApplications;
using CareBridge.BuildingBlocks.Testing.Identity;
using CareBridge.Hosting;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

// One PostgreSQL 18 container for the assembly; the fixture creates the BFF's database in it.
[assembly: AssemblyFixture(typeof(PostgresFixture))]

namespace Bff.Integration.Tests.Infrastructure;

/// <summary>
/// Keycloak with the CareBridge realm (started as the AppHost starts it, through
/// <see cref="CareBridgeIdentityHostingExtensions.AddCareBridgeKeycloak"/>), a PostgreSQL database migrated with the
/// BFF's migrations, an echo API for two contexts, and the real BFF on <see cref="BffUrl"/>, the URL the realm's
/// redirect URIs are built from.
/// </summary>
/// <param name="postgres">The assembly's PostgreSQL server.</param>
public sealed class BffWithKeycloakFixture(PostgresFixture postgres) : AspireAppFixture<BffWithKeycloakFixture>
{
    /// <summary>The BFF's browser-facing URL, as in the AppHost (<c>AppHost:BffUrl</c>).</summary>
    public static readonly Uri BffUrl = new("https://localhost:7100");

    /// <summary>The contexts routed to the echo API.</summary>
    public static readonly IReadOnlyList<string> Contexts = ["care-management", "audit"];

    private CareBridgeIdentityResources? _identity;
    private EchoApi? _echo;
    private KeycloakBffFactory? _factory;
    private KeycloakBffFactory? _demoFactory;

    /// <summary>Gets the BFF.</summary>
    public KeycloakBffFactory Factory => _factory ?? throw new InvalidOperationException("Not started; the tests need Docker.");

    /// <summary>
    /// Gets a second BFF on the same realm and database, as the AppHost runs it for a local demo (#100): Development, with
    /// the one-click demo sign-in on for the four personas and their generated passwords.
    /// </summary>
    public KeycloakBffFactory DemoFactory => _demoFactory ?? throw new InvalidOperationException("Not started; the tests need Docker.");

    /// <summary>Gets the connection string of the BFF's database.</summary>
    public string DatabaseConnectionString { get; private set; } = string.Empty;

    /// <inheritdoc />
    protected override IEnumerable<string> ResourcesToWaitFor => [CareBridgeIdentityHostingExtensions.KeycloakResourceName];

    /// <inheritdoc />
    protected override bool UseArm64SqlSidecar => false;

    private CareBridgeIdentityResources Identity =>
        _identity ?? throw new InvalidOperationException("Keycloak has not been added yet.");

    /// <inheritdoc />
    public override async ValueTask InitializeAsync()
    {
        await base.InitializeAsync();
        if (!DockerAvailability.ShouldRun)
        {
            return;
        }

        var ct = TestContext.Current.CancellationToken;
        var database = await postgres.CreateDatabaseAsync("bff", ct);
        DatabaseConnectionString = database.ConnectionString;
        (await MigrateAsync(database.ConnectionString, ct)).ShouldBe(0, "the BFF's migrations apply");

        _echo = await EchoApi.StartAsync();
        var authority = await Identity.Authority.GetValueAsync(ct) ?? throw new InvalidOperationException("No authority.");
        var clientSecret = await Identity.BffClientSecret.Resource.GetValueAsync(ct) ?? throw new InvalidOperationException("No client secret.");

        var settings = new Dictionary<string, string?>
        {
            ["Bff:Authority"] = authority,
            ["Bff:ClientId"] = CareBridgeIdentityHostingExtensions.BffClientId,
            ["Bff:ClientSecret"] = clientSecret,
            ["Bff:RequireHttpsMetadata"] = "false",
            [$"ConnectionStrings:{BffDbContext.ConnectionName}"] = database.ConnectionString,
        };
        foreach (var context in Contexts)
        {
            settings[$"Bff:Contexts:{context}:Address"] = _echo.Address.ToString();
        }

        _factory = new KeycloakBffFactory(settings);
        _ = _factory.Server;

        var demoSettings = new Dictionary<string, string?>(settings) { ["Bff:DemoSignIn:Enabled"] = "true" };
        foreach (var persona in CareBridgeIdentityHostingExtensions.Personas)
        {
            var key = persona.UserName.Replace('.', '-');
            demoSettings[$"Bff:DemoSignIn:Personas:{key}:UserName"] = persona.UserName;
            demoSettings[$"Bff:DemoSignIn:Personas:{key}:Password"] = await GetPasswordAsync(persona.UserName);
        }

        _demoFactory = new KeycloakBffFactory(demoSettings, Environments.Development);
        _ = _demoFactory.Server;
    }

    /// <summary>Gets the generated password of a persona.</summary>
    /// <param name="userName">The Keycloak user name, for example <c>dr.lee</c>.</param>
    /// <returns>The password.</returns>
    public async Task<string> GetPasswordAsync(string userName) =>
        await Identity.PersonaPasswords[userName].Resource.GetValueAsync(TestContext.Current.CancellationToken)
            ?? throw new InvalidOperationException($"The password of '{userName}' has no value.");

    /// <summary>
    /// Signs a persona in as a browser does: <c>GET /bff/login</c>, Keycloak's login form, then the BFF's
    /// <c>/signin-oidc</c>.
    /// </summary>
    /// <param name="userName">The Keycloak user name.</param>
    /// <param name="returnUrl">The <c>returnUrl</c>.</param>
    /// <returns>The browser with the session cookie, and the callback's response.</returns>
    public async Task<SignedInBrowser> SignInAsync(string userName, string returnUrl = "/")
    {
        var ct = TestContext.Current.CancellationToken;
        var browser = Factory.CreateClient(Factory.ClientOptions);

        using var login = await browser.GetAsync(new Uri($"/bff/login?returnUrl={Uri.EscapeDataString(returnUrl)}", UriKind.Relative), ct);
        login.StatusCode.ShouldBe(HttpStatusCode.Found);
        var authorizationUrl = login.Headers.Location.ShouldNotBeNull();

        // The Keycloak side of the browser: its login form and session cookies. The redirect URI is never called.
        using var keycloak = new OidcLoginClient(
            new Uri(await Identity.Authority.GetValueAsync(ct) ?? string.Empty),
            CareBridgeIdentityHostingExtensions.BffClientId,
            clientSecret: string.Empty,
            new Uri(BffUrl, BffPaths.SignInCallback));
        using var submitted = await keycloak.SubmitCredentialsAsync(authorizationUrl, userName, await GetPasswordAsync(userName), ct);
        submitted.StatusCode.ShouldBe(HttpStatusCode.Found);
        var callback = submitted.Headers.Location.ShouldNotBeNull();
        callback.GetLeftPart(UriPartial.Path).ShouldBe(new Uri(BffUrl, BffPaths.SignInCallback).ToString());

        var response = await browser.GetAsync(new Uri(callback.PathAndQuery, UriKind.Relative), ct);
        return new SignedInBrowser(browser, response);
    }

    /// <summary>Runs the BFF's migrations against a database, as the bff-migrator resource does.</summary>
    /// <param name="connectionString">The database.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The migration worker's exit code: 0 on success.</returns>
    public static async Task<int> MigrateAsync(string connectionString, CancellationToken cancellationToken)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            DisableDefaults = true,
            EnvironmentName = Environments.Development,
        });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"ConnectionStrings:{BffDbContext.ConnectionName}"] = connectionString,
        });
        builder.AddCareBridgeDbContext<BffDbContext>(BffDbContext.ConnectionName);
        builder.AddMigrationWorker<BffDbContext>();

        using var host = builder.Build();
        return await host.RunMigrationWorkerAsync(cancellationToken);
    }

    /// <inheritdoc />
    protected override Task<IDistributedApplicationTestingBuilder> CreateBuilderAsync(CancellationToken cancellationToken) =>
        Task.FromResult(DistributedApplicationTestingBuilder.Create());

    /// <inheritdoc />
    protected override void ConfigureBuilder(IDistributedApplicationTestingBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        _identity = builder.AddCareBridgeKeycloak(Path.Combine(AppContext.BaseDirectory, "carebridge-realm.json"), BffUrl);
    }

    /// <inheritdoc />
    protected override async ValueTask DisposeAsyncCore()
    {
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }

        if (_demoFactory is not null)
        {
            await _demoFactory.DisposeAsync();
        }

        if (_echo is not null)
        {
            await _echo.DisposeAsync();
        }

        await base.DisposeAsyncCore();
    }
}

/// <summary>The real BFF host on <see cref="BffWithKeycloakFixture.BffUrl"/>, with the given settings.</summary>
public sealed class KeycloakBffFactory : WebApplicationFactory<Program>
{
    private readonly IReadOnlyDictionary<string, string?> _settings;
    private readonly string _environment;

    /// <summary>Initializes a new instance of the <see cref="KeycloakBffFactory"/> class.</summary>
    /// <param name="settings">The BFF's configuration.</param>
    /// <param name="environment">The host environment; Production unless a test needs Development (the demo sign-in).</param>
    public KeycloakBffFactory(IReadOnlyDictionary<string, string?> settings, string? environment = null)
    {
        _settings = settings;
        _environment = environment ?? Environments.Production;
        ClientOptions.BaseAddress = BffWithKeycloakFixture.BffUrl;
        ClientOptions.AllowAutoRedirect = false;
        ClientOptions.HandleCookies = true;
    }

    /// <inheritdoc />
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.UseEnvironment(_environment);
        foreach (var (key, value) in _settings)
        {
            builder.UseSetting(key, value);
        }
    }
}

/// <summary>A browser with a BFF session.</summary>
/// <param name="Browser">The client, with the session cookie in its cookie container.</param>
/// <param name="Callback">The response of <c>/signin-oidc</c>.</param>
public sealed record SignedInBrowser(HttpClient Browser, HttpResponseMessage Callback) : IDisposable
{
    /// <inheritdoc />
    public void Dispose()
    {
        Callback.Dispose();
        Browser.Dispose();
    }
}
