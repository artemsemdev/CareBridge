using System.Net;
using System.Net.Http.Json;
using Bff.Tests.Infrastructure;
using CareBridge.Bff;
using CareBridge.Bff.Endpoints;
using CareBridge.BuildingBlocks.Testing.Auth;
using Microsoft.Extensions.DependencyInjection;

namespace Bff.Tests;

/// <summary>
/// Aspire run mode: the SPA's Vite dev server and the legacy SPA's behind the BFF, with the session reads counted.
/// </summary>
public sealed class DevServerBffHost : BffHost
{
    /// <summary>Gets the counting session store.</summary>
    public CountingTicketStore Store => Factory.Services.GetRequiredService<CountingTicketStore>();

    /// <inheritdoc />
    protected override IReadOnlyDictionary<string, string?> Settings => new Dictionary<string, string?>
    {
        ["Bff:Spa:DevServerAddress"] = Echo.Address.ToString(),
        ["Bff:Legacy:UiAddress"] = Echo.Address.ToString(),
    };

    /// <inheritdoc />
    protected override void ConfigureServices(IServiceCollection services) => CountingTicketStore.Register(services);
}

/// <summary>A <see cref="DevServerBffHost"/> with a rate limit of <see cref="PermitLimit"/> requests per user.</summary>
public sealed class RateLimitedDevServerBffHost : BffHost
{
    /// <summary>The permits per window.</summary>
    public const int PermitLimit = 3;

    /// <inheritdoc />
    protected override IReadOnlyDictionary<string, string?> Settings => new Dictionary<string, string?>
    {
        ["Bff:Spa:DevServerAddress"] = Echo.Address.ToString(),
        ["Bff:RateLimiting:PermitLimit"] = PermitLimit.ToString(System.Globalization.CultureInfo.InvariantCulture),
        ["Bff:RateLimiting:Window"] = "00:10:00",
    };
}

/// <summary>
/// The requests that need no session: a page load through the Vite dev server is hundreds of module requests, each with
/// the session cookie. They must not read the session from the database (one connection each), slide its expiry or
/// count against the user's rate limit, while the API calls of the same browser still read it, every time.
/// </summary>
public sealed class SessionlessRequestTests(DevServerBffHost host) : IClassFixture<DevServerBffHost>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("/")]
    [InlineData("/cases/42")]
    [InlineData("/@vite/client")]
    [InlineData("/@react-refresh")]
    [InlineData("/src/main.tsx")]
    [InlineData("/node_modules/.vite/deps/react.js?v=0a1b2c3d")]
    [InlineData("/legacy/")]
    [InlineData("/legacy/src/main.tsx")]
    public async Task DevServerRequests_OfASignedInBrowser_NeverReadTheSession(string path)
    {
        using var session = await host.Factory.SignInAsync(Personas.Cora);
        host.Store.Reset();

        using var asset = await session.Browser.GetAsync(new Uri(path, UriKind.Relative), Ct);

        asset.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await asset.ReadEchoAsync()).Header("Cookie").ShouldBeNull("the session cookie never reaches the dev server");
        asset.Headers.GetValues("Content-Security-Policy").Single().ShouldContain("script-src 'self' 'unsafe-inline'");
        host.Store.Retrievals.ShouldBe(0);

        using var user = await session.Browser.GetApiAsync(BffPaths.User);

        user.StatusCode.ShouldBe(HttpStatusCode.OK, "the same browser's API calls are still signed in");
        host.Store.Retrievals.ShouldBe(1, "every API call still reads the session");
    }

    [Fact]
    public async Task APageLoad_ReadsTheSession_OncePerApiCall_NotPerModule()
    {
        using var session = await host.Factory.SignInAsync(Personas.Cora);
        host.Store.Reset();

        var modules = Enumerable.Range(0, 200).Select(index => $"/src/features/module-{index}.tsx").Prepend("/@vite/client").Prepend("/");
        foreach (var batch in modules.Chunk(20))
        {
            var responses = await Task.WhenAll(batch.Select(path => session.Browser.GetAsync(new Uri(path, UriKind.Relative), Ct)));
            responses.ShouldAllBe(response => response.StatusCode == HttpStatusCode.OK);
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }

        using var user = await session.Browser.GetApiAsync(BffPaths.User);
        using var cases = await session.Browser.GetApiAsync($"/api/{BffFactory.ContextName}/v1/cases");

        user.StatusCode.ShouldBe(HttpStatusCode.OK);
        cases.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await cases.ReadEchoAsync()).Subject.ShouldBe(Personas.Cora.Subject);
        host.Store.Retrievals.ShouldBe(2);
    }

    [Fact]
    public async Task ApiAndBffCalls_StillNeedTheSession_AndTheAntiForgeryHeader()
    {
        using var browser = host.Factory.CreateBrowser();
        using var session = await host.Factory.SignInAsync(Personas.Cora);

        using var anonymous = await browser.GetApiAsync($"/api/{BffFactory.ContextName}/v1/cases");
        using var withoutHeader = await session.Browser.GetAsync(new Uri(BffPaths.User, UriKind.Relative), Ct);

        anonymous.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        anonymous.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        withoutHeader.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task TheOidcCallbacks_StillReachTheHandler_ThroughTheDevServerCatchAll()
    {
        // /signin-oidc and /signout-callback-oidc match the dev server's catch-all route too: the OpenID Connect handler
        // must still answer them, or no one could sign in or out in Aspire run mode.
        using var session = await host.Factory.SignInAsync(Personas.DrLee, "/cases/7");

        session.Callback.StatusCode.ShouldBe(HttpStatusCode.Found);
        session.Callback.Headers.Location.ShouldNotBeNull().ToString().ShouldBe("/cases/7");
        session.Callback.Headers.GetValues("Set-Cookie").ShouldContain(header => header.StartsWith("__Host-carebridge-session=", StringComparison.Ordinal));

        using var logout = await session.Browser.SendApiAsync(HttpMethod.Post, BffPaths.Logout);
        var logoutUrl = (await logout.Content.ReadFromJsonAsync<LogoutResponse>(Ct)).ShouldNotBeNull().LogoutUrl;
        using var endSession = await session.Browser.GetAsync(new Uri(logoutUrl, UriKind.Relative), Ct);
        using var idp = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
        using var providerLogout = await idp.GetAsync(endSession.Headers.Location.ShouldNotBeNull(), Ct);
        var signedOut = providerLogout.Headers.Location.ShouldNotBeNull();
        signedOut.AbsolutePath.ShouldBe(BffPaths.SignOutCallback);

        using var callback = await session.Browser.GetAsync(new Uri(signedOut.PathAndQuery, UriKind.Relative), Ct);

        callback.StatusCode.ShouldBe(HttpStatusCode.Redirect, "the handler redirects; the dev server would have answered 200");
        callback.Headers.Location.ShouldNotBeNull().ToString().ShouldBe("/");
    }

    [Fact]
    public async Task AFrontChannelLogout_ThroughTheDevServerCatchAll_StillRevokesTheSession()
    {
        // The provider's front-channel logout, GET /signout-oidc?sid=..., is answered by the OpenID Connect handler,
        // which reads the session to check its sid and then removes it: the catch-all must not make it sessionless.
        using var session = await host.Factory.SignInAsync(Personas.Omar);
        var cookie = SessionCookie(session);
        var sessionsBefore = await host.Factory.CountSessionsAsync();

        using var forged = await session.Browser.GetAsync(new Uri("/signout-oidc?sid=another-session", UriKind.Relative), Ct);

        (await host.Factory.CountSessionsAsync()).ShouldBe(sessionsBefore, "a logout for another sid ends nothing");
        using (var stillSignedIn = await ReplayAsync(cookie, BffPaths.User))
        {
            stillSignedIn.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using var logout = await session.Browser.GetAsync(new Uri($"/signout-oidc?sid=session-{Personas.Omar.Key}", UriKind.Relative), Ct);

        logout.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await host.Factory.CountSessionsAsync()).ShouldBe(sessionsBefore - 1);
        using var replayed = await ReplayAsync(cookie, BffPaths.User);
        replayed.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task SignOut_StillRevokesTheSessionAtOnce()
    {
        using var session = await host.Factory.SignInAsync(Personas.Omar);
        var cookie = SessionCookie(session);
        using (var before = await ReplayAsync(cookie, BffPaths.User))
        {
            before.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using var logout = await session.Browser.SendApiAsync(HttpMethod.Post, BffPaths.Logout);
        logout.StatusCode.ShouldBe(HttpStatusCode.OK);

        using var user = await ReplayAsync(cookie, BffPaths.User);
        using var api = await ReplayAsync(cookie, $"/api/{BffFactory.ContextName}/v1/cases");
        user.StatusCode.ShouldBe(HttpStatusCode.Unauthorized, "the next API call after the logout is refused");
        api.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        // The dev server still answers the old cookie, without it and without a session.
        using var asset = await ReplayAsync(cookie, "/src/main.tsx");
        asset.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await asset.ReadEchoAsync()).Header("Cookie").ShouldBeNull();
    }

    private static string SessionCookie(SignedInBrowser session) =>
        session.Callback.Headers.GetValues("Set-Cookie")
            .Single(header => header.StartsWith("__Host-carebridge-session=", StringComparison.Ordinal))
            .Split(';')[0];

    /// <summary>Sends a copy of a session cookie from a fresh browser, with <c>X-CSRF: 1</c>.</summary>
    private async Task<HttpResponseMessage> ReplayAsync(string cookie, string path)
    {
        using var browser = host.Factory.CreateBrowser();
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(path, UriKind.Relative));
        request.Headers.Add("Cookie", cookie);
        request.Headers.Add(BffPaths.CsrfHeader, BffPaths.CsrfHeaderValue);
        return await browser.SendAsync(request, Ct);
    }
}

/// <summary>The rate limit counts a user's API and BFF calls only, never the dev server's module requests.</summary>
public sealed class DevServerRateLimitTests(RateLimitedDevServerBffHost host) : IClassFixture<RateLimitedDevServerBffHost>
{
    [Fact]
    public async Task DevServerRequests_DoNotSpendTheUsersPermits()
    {
        using var session = await host.Factory.SignInAsync(Personas.Cora);

        for (var request = 0; request < 10 * RateLimitedDevServerBffHost.PermitLimit; request++)
        {
            using var asset = await session.Browser.GetAsync(new Uri($"/src/module-{request}.tsx", UriKind.Relative), TestContext.Current.CancellationToken);
            asset.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        for (var request = 0; request < RateLimitedDevServerBffHost.PermitLimit; request++)
        {
            using var allowed = await session.Browser.GetApiAsync(BffPaths.User);
            allowed.StatusCode.ShouldBe(HttpStatusCode.OK, "the module requests spent none of the user's permits");
        }

        using var limited = await session.Browser.GetApiAsync(BffPaths.User);
        limited.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
    }
}
