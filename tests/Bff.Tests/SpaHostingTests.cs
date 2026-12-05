using System.Net;
using Bff.Tests.Infrastructure;
using CareBridge.Bff;
using CareBridge.BuildingBlocks.Testing.Auth;
using Microsoft.Extensions.DependencyInjection;

namespace Bff.Tests;

/// <summary>A BFF that serves a small SPA build from a temporary folder, as the container image serves wwwroot.</summary>
public sealed class SpaBffHost : BffHost
{
    /// <summary>The markup of the build's index.html.</summary>
    public const string IndexHtml = """<!doctype html><html><head><script type="module" src="/assets/index-Ab12Cd34.js"></script></head><body><div id="root"></div></body></html>""";

    /// <summary>The path of the build's hashed script.</summary>
    public const string HashedAsset = "/assets/index-Ab12Cd34.js";

    private readonly string _root = Path.Combine(Path.GetTempPath(), $"carebridge-bff-spa-{Guid.NewGuid():N}");

    /// <summary>Initializes a new instance of the <see cref="SpaBffHost"/> class and writes the build.</summary>
    public SpaBffHost()
    {
        Directory.CreateDirectory(Path.Combine(_root, "assets"));
        File.WriteAllText(Path.Combine(_root, "index.html"), IndexHtml);
        File.WriteAllText(Path.Combine(_root, "assets", "index-Ab12Cd34.js"), "export const app = 1;");
        File.WriteAllText(Path.Combine(_root, "favicon.svg"), "<svg xmlns=\"http://www.w3.org/2000/svg\"/>");
        Settings = new Dictionary<string, string?> { ["Bff:Spa:RootPath"] = _root };
    }

    /// <summary>Gets the counting session store.</summary>
    public CountingTicketStore Store => Factory.Services.GetRequiredService<CountingTicketStore>();

    /// <inheritdoc />
    protected override IReadOnlyDictionary<string, string?> Settings { get; }

    /// <inheritdoc />
    protected override void ConfigureServices(IServiceCollection services) => CountingTicketStore.Register(services);

    /// <inheritdoc />
    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        Directory.Delete(_root, recursive: true);
    }
}

/// <summary>
/// The SPA from the BFF's origin (ADR-018 §1) and the browser security headers on SPA and API responses alike (#49).
/// </summary>
public sealed class SpaHostingTests(SpaBffHost host) : IClassFixture<SpaBffHost>
{
    private const string StrictCsp =
        "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; font-src 'self' data:; "
        + "connect-src 'self'; manifest-src 'self'; worker-src 'self'; object-src 'none'; base-uri 'none'; "
        + "form-action 'self'; frame-ancestors 'none'; upgrade-insecure-requests";

    [Theory]
    [InlineData("/")]
    [InlineData("/cases/42")]
    [InlineData("/tasks?status=open")]
    public async Task Navigations_GetIndexHtml_Anonymously_WithNoCache(string path)
    {
        using var browser = host.Factory.CreateBrowser();

        using var response = await browser.GetAsync(new Uri(path, UriKind.Relative), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("text/html");
        response.Headers.CacheControl?.NoCache.ShouldBeTrue();
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldBe(SpaBffHost.IndexHtml);
    }

    [Fact]
    public async Task HashedAssets_AreCachedForAYear_AndImmutable()
    {
        using var browser = host.Factory.CreateBrowser();

        using var response = await browser.GetAsync(new Uri(SpaBffHost.HashedAsset, UriKind.Relative), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.CacheControl.ShouldNotBeNull().ToString().ShouldBe("public, max-age=31536000, immutable");
    }

    [Theory]
    [InlineData(SpaBffHost.HashedAsset, "text/javascript")]
    [InlineData("/favicon.svg", "image/svg+xml")]
    [InlineData("/index.html", "text/html")]
    public async Task TextFiles_NameTheirCharset(string path, string mediaType)
    {
        using var browser = host.Factory.CreateBrowser();

        using var response = await browser.GetAsync(new Uri(path, UriKind.Relative), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var contentType = response.Content.Headers.ContentType.ShouldNotBeNull();
        contentType.MediaType.ShouldBe(mediaType);
        contentType.CharSet.ShouldBe("utf-8");
    }

    [Fact]
    public async Task UnhashedFiles_AreRevalidated()
    {
        using var browser = host.Factory.CreateBrowser();

        using var response = await browser.GetAsync(new Uri("/favicon.svg", UriKind.Relative), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.CacheControl?.NoCache.ShouldBeTrue();
    }

    [Theory]
    [InlineData("/assets/index-Old00000.js")]
    [InlineData("/robots.txt")]
    public async Task MissingFiles_Get404_NotIndexHtml(string path)
    {
        using var browser = host.Factory.CreateBrowser();

        using var response = await browser.GetAsync(new Uri(path, UriKind.Relative), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task ApiAndBffPaths_NeverFallBackToIndexHtml()
    {
        using var session = await host.Factory.SignInAsync(Personas.Cora);

        using var api = await session.Browser.GetApiAsync("/api/no-such-context/x");
        using var bff = await session.Browser.GetApiAsync("/bff/no-such-endpoint");

        api.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        bff.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        api.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/cases/42")]
    [InlineData(SpaBffHost.HashedAsset)]
    [InlineData("/favicon.svg")]
    [InlineData("/assets/index-Old00000.js")]
    public async Task TheSpa_NeverReadsTheSession_ButTheApiCallsStillDo(string path)
    {
        using var session = await host.Factory.SignInAsync(Personas.Cora);
        host.Store.Reset();

        using var response = await session.Browser.GetAsync(new Uri(path, UriKind.Relative), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBeOneOf(HttpStatusCode.OK, HttpStatusCode.NotFound);
        AssertSecurityHeaders(response);
        host.Store.Retrievals.ShouldBe(0);

        using var user = await session.Browser.GetApiAsync(BffPaths.User);
        user.StatusCode.ShouldBe(HttpStatusCode.OK);
        host.Store.Retrievals.ShouldBe(1);
    }

    [Fact]
    public async Task APostToAClientRoute_Gets405()
    {
        using var browser = host.Factory.CreateBrowser();

        using var response = await browser.PostAsync(new Uri("/cases", UriKind.Relative), content: null, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.MethodNotAllowed);
    }

    [Fact]
    public async Task SpaResponses_CarryTheSecurityHeaders_AndHsts()
    {
        using var browser = host.Factory.CreateBrowser();

        using var response = await browser.GetAsync(new Uri("/", UriKind.Relative), TestContext.Current.CancellationToken);

        AssertSecurityHeaders(response);
        response.Headers.GetValues("Strict-Transport-Security").Single().ShouldBe("max-age=31536000; includeSubDomains");
    }

    [Fact]
    public async Task ProxiedApiResponses_CarryTheSecurityHeaders_AndLoseTheDownstreamStackAndCookies()
    {
        using var session = await host.Factory.SignInAsync(Personas.Cora);

        using var response = await session.Browser.GetApiAsync($"/api/{BffFactory.ContextName}/items");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        AssertSecurityHeaders(response);
        response.Headers.Contains("Set-Cookie").ShouldBeFalse();
        response.Headers.Contains("Server").ShouldBeFalse();
        response.Headers.Contains("X-Powered-By").ShouldBeFalse();
        response.Headers.GetValues("X-Downstream").Single().ShouldBe("kept");
        response.Headers.CacheControl.ShouldNotBeNull().ToString().ShouldBe("no-store");
        // HstsMiddleware writes the header before YARP forwards; it must survive the proxy (ZAP 10035, #93).
        response.Headers.GetValues("Strict-Transport-Security").Single().ShouldBe("max-age=31536000; includeSubDomains");
    }

    [Fact]
    public async Task ProxiedApiResponses_KeepTheServicesOwnCachePolicy()
    {
        using var session = await host.Factory.SignInAsync(Personas.Cora);
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri($"/api/{BffFactory.ContextName}/items", UriKind.Relative));
        request.Headers.Add(BffPaths.CsrfHeader, BffPaths.CsrfHeaderValue);
        request.Headers.Add(EchoApi.CacheControlHeader, "private, max-age=60");

        using var response = await session.Browser.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var cacheControl = response.Headers.CacheControl.ShouldNotBeNull();
        cacheControl.Private.ShouldBeTrue();
        cacheControl.MaxAge.ShouldBe(TimeSpan.FromSeconds(60));
        cacheControl.NoStore.ShouldBeFalse();
    }

    [Fact]
    public async Task ProblemResponses_CarryTheSecurityHeaders()
    {
        using var browser = host.Factory.CreateBrowser();

        using var response = await browser.GetApiAsync(BffPaths.User);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        AssertSecurityHeaders(response);
        response.Headers.CacheControl?.NoStore.ShouldBeTrue();
    }

    private static void AssertSecurityHeaders(HttpResponseMessage response)
    {
        string Header(string name) => response.Headers.GetValues(name).Single();

        Header("Content-Security-Policy").ShouldBe(StrictCsp);
        Header("X-Content-Type-Options").ShouldBe("nosniff");
        Header("X-Frame-Options").ShouldBe("DENY");
        Header("Referrer-Policy").ShouldBe("no-referrer");
        Header("Cross-Origin-Opener-Policy").ShouldBe("same-origin");
        Header("Cross-Origin-Embedder-Policy").ShouldBe("require-corp");
        Header("Cross-Origin-Resource-Policy").ShouldBe("same-origin");
        Header("Permissions-Policy").ShouldContain("camera=()");
        Header("Permissions-Policy").ShouldContain("geolocation=()");
    }
}
