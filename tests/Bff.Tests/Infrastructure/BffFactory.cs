using System.Net;
using CareBridge.Bff;
using CareBridge.Bff.Persistence;
using CareBridge.Bff.Sessions;
using CareBridge.BuildingBlocks.Testing.Auth;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Bff.Tests.Infrastructure;

/// <summary>
/// The real BFF host (Production environment unless a test asks for another) in front of a <see cref="FakeOidcProvider"/> and an <see cref="EchoApi"/>
/// that stands in for the v2 context APIs. Sessions and Data Protection keys live in an EF
/// Core InMemory database of their own; everything else is the production composition. Settings can be overridden per
/// factory, for example a small rate limit.
/// </summary>
public sealed class BffFactory : WebApplicationFactory<Program>
{
    /// <summary>The browser-facing base address. HTTPS, as the <c>__Host-</c> cookie requires.</summary>
    public static readonly Uri BaseAddress = new("https://bff.carebridge.test/");

    /// <summary>A v2 context routed to the echo API with the default audience.</summary>
    public const string ContextName = "care-management";

    /// <summary>The default audience of <see cref="ContextName"/>.</summary>
    public const string ContextAudience = "carebridge-care-management";

    /// <summary>A second v2 context with an explicit audience.</summary>
    public const string SecondContextName = "monitoring";

    /// <summary>The configured audience of <see cref="SecondContextName"/>.</summary>
    public const string SecondContextAudience = "carebridge-monitoring-api";

    private readonly FakeOidcProvider _provider;
    private readonly EchoApi _echo;
    private readonly IReadOnlyDictionary<string, string?> _settings;
    private readonly Action<IServiceCollection>? _configureServices;
    private readonly string _environment;
    private readonly string _databaseName = $"bff-{Guid.NewGuid():N}";

    /// <summary>Initializes a new instance of the <see cref="BffFactory"/> class.</summary>
    /// <param name="provider">The identity provider.</param>
    /// <param name="echo">The downstream API.</param>
    /// <param name="settings">Configuration overrides, for example <c>Bff:RateLimiting:PermitLimit</c>.</param>
    /// <param name="configureServices">Extra service changes, applied last.</param>
    /// <param name="environment">The host environment; Production by default, Testing for the chaos tests (#92).</param>
    public BffFactory(
        FakeOidcProvider provider,
        EchoApi echo,
        IReadOnlyDictionary<string, string?>? settings = null,
        Action<IServiceCollection>? configureServices = null,
        string? environment = null)
    {
        _provider = provider;
        _echo = echo;
        _settings = settings ?? new Dictionary<string, string?>();
        _configureServices = configureServices;
        _environment = environment ?? Environments.Production;
        ClientOptions.BaseAddress = BaseAddress;
        ClientOptions.AllowAutoRedirect = false;
        ClientOptions.HandleCookies = true;
    }

    /// <summary>Gets the identity provider.</summary>
    public FakeOidcProvider Provider => _provider;

    /// <summary>Creates a browser: a client that keeps cookies and does not follow redirects.</summary>
    /// <returns>The client.</returns>
    public HttpClient CreateBrowser() => CreateClient(ClientOptions);

    /// <summary>
    /// Signs <paramref name="persona"/> in the way a browser does: <c>GET /bff/login</c>, the provider's authorization
    /// endpoint, then the BFF's <c>/signin-oidc</c> callback.
    /// </summary>
    /// <param name="persona">The user.</param>
    /// <param name="returnUrl">The <c>returnUrl</c> of the login.</param>
    /// <returns>The signed-in browser and the callback's response.</returns>
    public async Task<SignedInBrowser> SignInAsync(Persona persona, string returnUrl = "/")
    {
        var browser = CreateBrowser();
        using var login = await browser.GetAsync(new Uri($"/bff/login?returnUrl={Uri.EscapeDataString(returnUrl)}", UriKind.Relative), TestContext.Current.CancellationToken);
        login.StatusCode.ShouldBe(HttpStatusCode.Found);
        var authorizationUrl = login.Headers.Location.ShouldNotBeNull();
        authorizationUrl.GetLeftPart(UriPartial.Authority).ShouldBe(_provider.Authority.GetLeftPart(UriPartial.Authority));

        _provider.NextUser = persona;
        using var idp = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
        using var authorize = await idp.GetAsync(authorizationUrl, TestContext.Current.CancellationToken);
        authorize.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var callback = authorize.Headers.Location.ShouldNotBeNull();
        callback.GetLeftPart(UriPartial.Path).ShouldBe(new Uri(BaseAddress, BffPaths.SignInCallback).ToString());

        var response = await browser.GetAsync(new Uri(callback.PathAndQuery, UriKind.Relative), TestContext.Current.CancellationToken);
        return new SignedInBrowser(browser, response);
    }

    /// <summary>Counts the server-side sessions.</summary>
    /// <returns>The number of rows in <c>user_sessions</c>.</returns>
    public async Task<int> CountSessionsAsync()
    {
        await using var scope = Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<BffDbContext>().UserSessions.CountAsync(TestContext.Current.CancellationToken);
    }

    /// <inheritdoc />
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.UseEnvironment(_environment);

        var settings = new Dictionary<string, string?>
        {
            ["Bff:Authority"] = _provider.Authority.ToString().TrimEnd('/'),
            ["Bff:ClientId"] = FakeOidcProvider.ClientId,
            ["Bff:ClientSecret"] = _provider.ClientSecret,
            ["Bff:RequireHttpsMetadata"] = "false",
            [$"Bff:Contexts:{ContextName}:Address"] = _echo.Address.ToString(),
            [$"Bff:Contexts:{SecondContextName}:Address"] = _echo.Address.ToString(),
            [$"Bff:Contexts:{SecondContextName}:Audience"] = SecondContextAudience,
            ["Bff:Spa:RootPath"] = Path.Combine(AppContext.BaseDirectory, "no-spa-build"),
            // Never opened: the tests replace the PostgreSQL DbContext with InMemory.
            [$"ConnectionStrings:{BffDbContext.ConnectionName}"] = "Host=localhost;Database=bff-tests-unused",
        };
        foreach (var (key, value) in _settings)
        {
            settings[key] = value;
        }

        foreach (var (key, value) in settings)
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<DbContextOptions<BffDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<BffDbContext>>();
            services.AddDbContext<BffDbContext>(options => options.UseInMemoryDatabase(_databaseName));

            // The clean-up uses ExecuteDeleteAsync, which InMemory does not support; TicketStoreTests cover expiry.
            var cleaner = services.Single(descriptor => descriptor.ImplementationType == typeof(ExpiredSessionCleaner));
            services.Remove(cleaner);

            _configureServices?.Invoke(services);
        });
    }
}

/// <summary>A browser with a BFF session.</summary>
/// <param name="Browser">The client, with the session cookie in its cookie container.</param>
/// <param name="Callback">The response of <c>/signin-oidc</c>, which set the session cookie.</param>
public sealed record SignedInBrowser(HttpClient Browser, HttpResponseMessage Callback) : IDisposable
{
    /// <inheritdoc />
    public void Dispose()
    {
        Callback.Dispose();
        Browser.Dispose();
    }
}
