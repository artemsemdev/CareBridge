using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Bff.Tests.Infrastructure;
using CareBridge.BuildingBlocks.Testing.Auth;

namespace Bff.Tests;

/// <summary>
/// The YARP routes (ADR-018 §3, #49): <c>/api/{context}/{**rest}</c> with an exchanged token for the context's
/// audience, the legacy prefixes to the legacy gateway with no token, and what is and is not forwarded (F13).
/// </summary>
public sealed class ProxyTests(BffHost host) : IClassFixture<BffHost>
{
    [Fact]
    public async Task AContextRoute_ForwardsToTheApiPrefix_WithABearerForTheContextAudience()
    {
        using var session = await host.Factory.SignInAsync(Personas.DrLee);

        using var response = await session.Browser.GetApiAsync($"/api/{BffFactory.ContextName}/cases/42/plan?include=goals&page=2");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var echo = await response.ReadEchoAsync();
        echo.Path.ShouldBe("/api/cases/42/plan");
        echo.Query.ShouldBe("?include=goals&page=2");
        echo.Audience.ShouldBe(BffFactory.ContextAudience);
        echo.Subject.ShouldBe(Personas.DrLee.Subject);
    }

    [Fact]
    public async Task EachContext_GetsATokenForItsOwnAudience()
    {
        using var session = await host.Factory.SignInAsync(Personas.Omar);

        using var first = await session.Browser.GetApiAsync($"/api/{BffFactory.ContextName}/x");
        using var second = await session.Browser.GetApiAsync($"/api/{BffFactory.SecondContextName}/x");

        (await first.ReadEchoAsync()).Audience.ShouldBe(BffFactory.ContextAudience);
        (await second.ReadEchoAsync()).Audience.ShouldBe(BffFactory.SecondContextAudience);
    }

    [Fact]
    public async Task TheTokenExchange_SendsTheAudienceAsBothAudienceAndScope_AndIsCachedPerAudience()
    {
        using var session = await host.Factory.SignInAsync(Personas.Ava);
        var before = host.Provider.Exchanges.Count;

        for (var call = 0; call < 3; call++)
        {
            using var response = await session.Browser.GetApiAsync($"/api/{BffFactory.SecondContextName}/x");
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        var exchanges = host.Provider.Exchanges.Skip(before).ToList();
        var exchange = exchanges.ShouldHaveSingleItem("one exchange, then the cached token until shortly before expiry");
        exchange.Audience.ShouldBe(BffFactory.SecondContextAudience);
        exchange.Scope.ShouldBe(BffFactory.SecondContextAudience);
        exchange.SubjectTokenType.ShouldBe("urn:ietf:params:oauth:token-type:access_token");
        exchange.RequestedTokenType.ShouldBe("urn:ietf:params:oauth:token-type:access_token");
    }

    [Fact]
    public async Task TheBrowsersCookieCsrfAndAuthorizationHeaders_NeverReachTheApi_OtherHeadersDo()
    {
        using var session = await host.Factory.SignInAsync(Personas.Cora);

        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri($"/api/{BffFactory.ContextName}/tasks", UriKind.Relative))
        {
            Content = new StringContent("""{"title":"Call patient"}""", Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("X-CSRF", "1");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "forged-by-the-browser");
        request.Headers.Add("X-Correlation-Id", "corr-123");
        request.Headers.Add("Idempotency-Key", "idem-456");
        request.Headers.Accept.ParseAdd("application/json");
        using var response = await session.Browser.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var echo = await response.ReadEchoAsync();
        echo.Method.ShouldBe("POST");
        echo.Header("Cookie").ShouldBeNull();
        echo.Header("X-CSRF").ShouldBeNull();
        echo.Header("Authorization").ShouldNotBeNull().ShouldNotContain("forged-by-the-browser");
        echo.Audience.ShouldBe(BffFactory.ContextAudience);
        echo.Header("X-Correlation-Id").ShouldBe("corr-123");
        echo.Header("Idempotency-Key").ShouldBe("idem-456");
        echo.Header("Accept").ShouldBe("application/json");
        echo.Header("Content-Type").ShouldNotBeNull().ShouldStartWith("application/json");
        echo.BodyLength.ShouldBe(Encoding.UTF8.GetByteCount("""{"title":"Call patient"}"""));
        echo.Header("X-Forwarded-Proto").ShouldBe("https");
        echo.Header("X-Forwarded-Host").ShouldBe(BffFactory.BaseAddress.Authority);
    }

    [Theory]
    [InlineData("/api/v1/cases/42", "/api/care-management/v1/cases/42")]
    [InlineData("/api/v1/cases/42?view=full#plan", "/api/care-management/v1/cases/42?view=full#plan")]
    [InlineData("/api/care-management/v1/cases/42", "/api/care-management/v1/cases/42")]
    [InlineData("/health/live", "/health/live")]
    [InlineData("https://care-management.internal/api/v1/cases/42", "https://care-management.internal/api/v1/cases/42")]
    public async Task AContextRoute_RewritesARelativeLocation_ToTheBrowsersPath(string sent, string expected)
    {
        using var session = await host.Factory.SignInAsync(Personas.Cora);

        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri($"/api/{BffFactory.ContextName}/v1/cases", UriKind.Relative))
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("X-CSRF", "1");
        request.Headers.Add(EchoApi.LocationHeader, sent);
        using var response = await session.Browser.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        response.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe(expected);
        (await response.ReadEchoAsync()).Path.ShouldBe("/api/v1/cases");
    }

    [Fact]
    public async Task ALegacyRoute_KeepsItsLocation()
    {
        using var session = await host.Factory.SignInAsync(Personas.Cora);

        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri("/api/audit", UriKind.Relative));
        request.Headers.Add("X-CSRF", "1");
        request.Headers.Add(EchoApi.LocationHeader, "/api/audit/42");
        using var response = await session.Browser.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        response.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe("/api/audit/42");
    }

    [Theory]
    [InlineData("/api/dashboard/summary")]
    [InlineData("/api/audit?caseId=42")]
    [InlineData("/api/audit/7")]
    [InlineData("/api/cases/42/timeline?category=alert")]
    [InlineData("/api/cases/42/audit")]
    public async Task LegacyPaths_GoToTheLegacyGatewayUnchanged_WithNoTokenAndNoIdentity(string path)
    {
        using var session = await host.Factory.SignInAsync(Personas.Cora);

        using var response = await session.Browser.GetApiAsync(path);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var echo = await response.ReadEchoAsync();
        (echo.Path + echo.Query).ShouldBe(path);
        echo.Header("Authorization").ShouldBeNull();
        echo.Header("Cookie").ShouldBeNull();
        echo.Header("X-CSRF").ShouldBeNull();
        echo.Headers.Keys.ShouldNotContain(key => key.StartsWith("X-User", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("GET", "/api/cases")]
    [InlineData("POST", "/api/cases")]
    [InlineData("GET", "/api/cases/42")]
    [InlineData("PATCH", "/api/cases/42")]
    [InlineData("GET", "/api/cases/42/care-plan")]
    public async Task CasesAndCarePlans_AreNoLongerProxiedToTheLegacyGateway(string method, string path)
    {
        // The care-management cutover (#68): cases and care plans are served by the context under
        // /api/care-management; the legacy case and care plan services are deleted.
        using var session = await host.Factory.SignInAsync(Personas.Cora);

        using var response = await session.Browser.SendApiAsync(new HttpMethod(method), path);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
    }

    [Theory]
    [InlineData("GET", "/api/alerts")]
    [InlineData("GET", "/api/alerts?status=Open")]
    [InlineData("PATCH", "/api/alerts/7/acknowledge")]
    [InlineData("PATCH", "/api/alerts/7/resolve")]
    [InlineData("GET", "/api/cases/42/alerts")]
    [InlineData("GET", "/api/cases/42/observations?type=SpO2")]
    [InlineData("POST", "/api/cases/42/observations")]
    public async Task ObservationsAndAlerts_AreNoLongerProxiedToTheLegacyGateway(string method, string path)
    {
        // The monitoring cutover (#76): observations and alerts are served by the context under /api/monitoring; the
        // legacy observation service and care-gap engine are deleted.
        using var session = await host.Factory.SignInAsync(Personas.Cora);

        using var response = await session.Browser.SendApiAsync(new HttpMethod(method), path);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
    }

    [Theory]
    [InlineData("GET", "/api/tasks")]
    [InlineData("GET", "/api/tasks?status=Open")]
    [InlineData("POST", "/api/tasks")]
    [InlineData("PATCH", "/api/tasks/7")]
    [InlineData("GET", "/api/cases/42/tasks")]
    [InlineData("POST", "/api/appointments")]
    [InlineData("PATCH", "/api/appointments/7")]
    [InlineData("GET", "/api/cases/42/appointments")]
    public async Task TasksAndAppointments_AreNoLongerProxiedToTheLegacyGateway(string method, string path)
    {
        // The coordination cutover (#83): tasks and appointments are served by the context under /api/coordination; the
        // legacy task, appointment and notification services are deleted.
        using var session = await host.Factory.SignInAsync(Personas.Cora);

        using var response = await session.Browser.SendApiAsync(new HttpMethod(method), path);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
    }

    [Fact]
    public async Task ABodyLargerThanTheLimit_Gets413ProblemDetails_BeforeItIsProxied()
    {
        using var session = await host.Factory.SignInAsync(Personas.Cora);

        using var content = new ByteArrayContent(new byte[(1024 * 1024) + 1]);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        using var response = await session.Browser.SendApiAsync(HttpMethod.Post, $"/api/{BffFactory.ContextName}/upload", content);

        response.StatusCode.ShouldBe(HttpStatusCode.RequestEntityTooLarge);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
    }

    [Fact]
    public async Task ABodyWithinTheLimit_IsProxied()
    {
        using var session = await host.Factory.SignInAsync(Personas.Cora);

        using var content = new ByteArrayContent(new byte[1024 * 1024]);
        using var response = await session.Browser.SendApiAsync(HttpMethod.Put, $"/api/{BffFactory.ContextName}/upload", content);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.ReadEchoAsync()).BodyLength.ShouldBe(1024 * 1024);
    }
}

/// <summary>Aspire run mode: the SPA's Vite dev server behind the BFF, anonymous, with the dev-server CSP.</summary>
public sealed class DevServerTests : IAsyncLifetime
{
    private FakeOidcProvider? _provider;
    private EchoApi? _devServer;
    private BffFactory? _factory;

    private BffFactory Factory => _factory!;

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        _provider = await FakeOidcProvider.StartAsync();
        _devServer = await EchoApi.StartAsync();
        _factory = new BffFactory(_provider, _devServer, new Dictionary<string, string?>
        {
            ["Bff:Spa:DevServerAddress"] = _devServer.Address.ToString(),
        });
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await _factory!.DisposeAsync();
        await _devServer!.DisposeAsync();
        await _provider!.DisposeAsync();
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/src/main.tsx")]
    [InlineData("/@vite/client")]
    [InlineData("/cases/42")]
    public async Task EveryOtherPath_IsProxiedToTheDevServer_Anonymously_WithoutTheCookie(string path)
    {
        using var browser = Factory.CreateBrowser();
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(path, UriKind.Relative));
        request.Headers.Add("Cookie", "__Host-carebridge-session=whatever");

        using var response = await browser.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var echo = await response.ReadEchoAsync();
        echo.Path.ShouldBe(path);
        echo.Header("Cookie").ShouldBeNull();
        response.Headers.GetValues("Content-Security-Policy").Single().ShouldContain("script-src 'self' 'unsafe-inline'");
    }

    [Fact]
    public async Task TheBffsOwnPaths_StillWin_OverTheDevServer()
    {
        using var browser = Factory.CreateBrowser();

        using var user = await browser.GetApiAsync("/bff/user");
        using var api = await browser.GetApiAsync($"/api/{BffFactory.ContextName}/x");
        using var health = await browser.GetAsync(new Uri("/health/live", UriKind.Relative), TestContext.Current.CancellationToken);

        user.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        api.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        health.StatusCode.ShouldBe(HttpStatusCode.OK);
    }
}
