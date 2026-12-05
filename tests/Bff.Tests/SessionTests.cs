using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Bff.Tests.Infrastructure;
using CareBridge.Bff;
using CareBridge.Bff.Authentication;
using CareBridge.Bff.Endpoints;
using CareBridge.BuildingBlocks.Security;
using CareBridge.BuildingBlocks.Testing.Auth;

namespace Bff.Tests;

/// <summary>
/// The OIDC session (ADR-018 §1): sign-in through the code flow, the <c>__Host-</c> cookie, <c>/bff/user</c>, 401 for
/// API calls versus a redirect for navigations, logout and the <c>returnUrl</c> checks.
/// </summary>
public sealed class SessionTests(BffHost host) : IClassFixture<BffHost>
{
    private BffFactory Factory => host.Factory;

    [Fact]
    public async Task AnonymousApiCall_Gets401ProblemDetails_NotARedirect()
    {
        using var browser = Factory.CreateBrowser();

        using var response = await browser.GetApiAsync($"/api/{BffFactory.ContextName}/items");

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        response.Headers.Location.ShouldBeNull();
    }

    [Theory]
    [InlineData("/bff/user")]
    public async Task AnonymousCalls_ToTheBffEndpoints_Get401(string path)
    {
        using var browser = Factory.CreateBrowser();

        using var response = await browser.GetApiAsync(path);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task AnonymousNavigation_ToAProtectedPage_RedirectsToLogin_WithTheReturnUrl()
    {
        using var browser = Factory.CreateBrowser();

        using var response = await browser.GetAsync(new Uri("/cases/42?tab=plan", UriKind.Relative), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var location = response.Headers.Location.ShouldNotBeNull();
        location.AbsolutePath.ShouldBe(BffPaths.Login);
        Uri.UnescapeDataString(location.Query).ShouldBe("?returnUrl=/cases/42?tab=plan");
    }

    [Fact]
    public async Task Login_StartsTheCodeFlow_WithPkceS256_AndNoTokenInTheBrowser()
    {
        using var browser = Factory.CreateBrowser();

        using var response = await browser.GetAsync(new Uri("/bff/login?returnUrl=/cases", UriKind.Relative), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Found);
        var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(response.Headers.Location.ShouldNotBeNull().Query);
        query["response_type"].ToString().ShouldBe("code");
        query["code_challenge_method"].ToString().ShouldBe("S256");
        query["redirect_uri"].ToString().ShouldBe(new Uri(BffFactory.BaseAddress, BffPaths.SignInCallback).ToString());
        // Query is the default response mode of the code flow, so the handler sends no response_mode (never form_post).
        (query.TryGetValue("response_mode", out var responseMode) ? responseMode.ToString() : "query").ShouldBe("query");
        query["scope"].ToString().Split(' ').ShouldBe(["openid", "profile"], ignoreOrder: true);
    }

    [Fact]
    public async Task Login_SetsTheCorrelationAndNonceCookies_WithTheSecurePrefix()
    {
        using var browser = Factory.CreateBrowser();

        using var response = await browser.GetAsync(new Uri("/bff/login?returnUrl=/cases", UriKind.Relative), TestContext.Current.CancellationToken);

        var cookies = response.Headers.GetValues("Set-Cookie").ToList();
        cookies.ShouldContain(cookie => cookie.StartsWith(BffAuthenticationExtensions.CorrelationCookiePrefix, StringComparison.Ordinal));
        cookies.ShouldContain(cookie => cookie.StartsWith(BffAuthenticationExtensions.NonceCookiePrefix, StringComparison.Ordinal));
        cookies.ShouldAllBe(cookie => cookie.StartsWith("__Secure-", StringComparison.Ordinal) || cookie.StartsWith("__Host-", StringComparison.Ordinal));
        cookies.ShouldAllBe(cookie => cookie.Contains("secure", StringComparison.OrdinalIgnoreCase) && cookie.Contains("httponly", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task SignIn_SetsTheHostPrefixedSessionCookie_HttpOnlySecureStrict_AndReturnsToTheReturnUrl()
    {
        using var session = await Factory.SignInAsync(Personas.DrLee, "/cases/7");

        session.Callback.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        session.Callback.Headers.Location.ShouldNotBeNull().ToString().ShouldBe("/cases/7");

        var cookie = session.Callback.Headers.GetValues("Set-Cookie")
            .Single(header => header.StartsWith("__Host-carebridge-session=", StringComparison.Ordinal));
        var attributes = cookie.Split(';', StringSplitOptions.TrimEntries).Skip(1).Select(attribute => attribute.ToLowerInvariant()).ToList();
        attributes.ShouldContain("path=/");
        attributes.ShouldContain("secure");
        attributes.ShouldContain("samesite=strict");
        attributes.ShouldContain("httponly");
        attributes.ShouldNotContain(attribute => attribute.StartsWith("domain=", StringComparison.Ordinal));
        attributes.ShouldNotContain(attribute => attribute.StartsWith("expires=", StringComparison.Ordinal), "a browser-session cookie");

        // The cookie holds only a session key, not the ticket with the tokens.
        var value = cookie.Split(';')[0]["__Host-carebridge-session=".Length..];
        value.Length.ShouldBeLessThan(1024);
        value.ShouldNotMatch(JwtShape.Pattern);
    }

    [Theory]
    [MemberData(nameof(AllPersonas))]
    public async Task User_ReturnsSubNameAndRoles_ForEachPersona_AndNeverAToken(string personaKey)
    {
        var persona = Personas.All.Single(candidate => candidate.Key == personaKey);
        using var session = await Factory.SignInAsync(persona);

        using var response = await session.Browser.GetApiAsync(BffPaths.User);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.CacheControl?.NoStore.ShouldBeTrue();
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        body.ShouldNotMatch(JwtShape.Pattern);
        response.Headers.SelectMany(header => header.Value).ShouldNotContain(value => Regex.IsMatch(value, JwtShape.Pattern));
        response.Content.Headers.SelectMany(header => header.Value).ShouldNotContain(value => Regex.IsMatch(value, JwtShape.Pattern));

        var user = (await response.Content.ReadFromJsonAsync<BffUserResponse>(TestContext.Current.CancellationToken)).ShouldNotBeNull();
        user.Sub.ShouldBe(persona.Subject);
        user.Name.ShouldBe(persona.DisplayName);
        user.Roles.ShouldBe([persona.Role]);
        user.Permissions.ShouldBe(RolePermissions.For([persona.Role]));
        user.Permissions.ShouldNotBeEmpty();
    }

    public static TheoryData<string> AllPersonas() => [.. Personas.All.Select(persona => persona.Key)];

    [Theory]
    [InlineData("https://evil.example/phish")]
    [InlineData("//evil.example/phish")]
    [InlineData("/\\evil.example/phish")]
    [InlineData("javascript:alert(1)")]
    [InlineData("evil.example")]
    public async Task Login_IgnoresANonLocalReturnUrl_AndReturnsToTheRoot(string returnUrl)
    {
        using var session = await Factory.SignInAsync(Personas.Cora, returnUrl);

        session.Callback.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        session.Callback.Headers.Location.ShouldNotBeNull().ToString().ShouldBe("/");
    }

    [Fact]
    public async Task Login_WhenAlreadySignedIn_RedirectsLocallyOnly()
    {
        using var session = await Factory.SignInAsync(Personas.Cora);

        using var local = await session.Browser.GetAsync(new Uri("/bff/login?returnUrl=/tasks", UriKind.Relative), TestContext.Current.CancellationToken);
        using var external = await session.Browser.GetAsync(new Uri("/bff/login?returnUrl=//evil.example", UriKind.Relative), TestContext.Current.CancellationToken);

        local.Headers.Location.ShouldNotBeNull().ToString().ShouldBe("/tasks");
        external.Headers.Location.ShouldNotBeNull().ToString().ShouldBe("/");
    }

    [Fact]
    public async Task Logout_DeletesTheServerSession_SoACopyOfTheOldCookieNoLongerWorks()
    {
        using var session = await Factory.SignInAsync(Personas.Omar);
        var stolenCookie = session.Callback.Headers.GetValues("Set-Cookie")
            .Single(header => header.StartsWith("__Host-carebridge-session=", StringComparison.Ordinal))
            .Split(';')[0];
        var sessionsBefore = await Factory.CountSessionsAsync();

        using var logout = await session.Browser.SendApiAsync(HttpMethod.Post, BffPaths.Logout);

        logout.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = (await logout.Content.ReadFromJsonAsync<LogoutResponse>(TestContext.Current.CancellationToken)).ShouldNotBeNull();
        body.LogoutUrl.ShouldStartWith($"{BffPaths.EndSession}?handle=");
        (await Factory.CountSessionsAsync()).ShouldBe(sessionsBefore - 1);
        host.Provider.RevokedRefreshTokens.ShouldNotBeEmpty();

        // Replay the old cookie from a fresh browser.
        using var attacker = Factory.CreateBrowser();
        using var replay = new HttpRequestMessage(HttpMethod.Get, new Uri(BffPaths.User, UriKind.Relative));
        replay.Headers.Add("Cookie", stolenCookie);
        replay.Headers.Add(BffPaths.CsrfHeader, BffPaths.CsrfHeaderValue);
        using var replayed = await attacker.SendAsync(replay, TestContext.Current.CancellationToken);
        replayed.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Logout_EndsTheSessionAtTheProvider_WithTheIdTokenHint_ThroughASingleUseHandle()
    {
        using var session = await Factory.SignInAsync(Personas.Ava);
        using var logout = await session.Browser.SendApiAsync(HttpMethod.Post, BffPaths.Logout);
        var logoutUrl = (await logout.Content.ReadFromJsonAsync<LogoutResponse>(TestContext.Current.CancellationToken)).ShouldNotBeNull().LogoutUrl;
        (await logout.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldNotMatch(JwtShape.Pattern);

        using var endSession = await session.Browser.GetAsync(new Uri(logoutUrl, UriKind.Relative), TestContext.Current.CancellationToken);
        endSession.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var location = endSession.Headers.Location.ShouldNotBeNull();
        location.GetLeftPart(UriPartial.Path).ShouldBe(new Uri(host.Provider.Authority, "/logout").ToString());
        var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(location.Query);
        query["id_token_hint"].ToString().ShouldMatch(JwtShape.Pattern);
        query["post_logout_redirect_uri"].ToString().ShouldBe(new Uri(BffFactory.BaseAddress, BffPaths.SignOutCallback).ToString());

        // The handle works once.
        using var again = await session.Browser.GetAsync(new Uri(logoutUrl, UriKind.Relative), TestContext.Current.CancellationToken);
        again.Headers.Location.ShouldNotBeNull().ToString().ShouldBe("/");
    }

    [Fact]
    public async Task Logout_WithoutASession_StillSucceeds()
    {
        using var browser = Factory.CreateBrowser();

        using var response = await browser.SendApiAsync(HttpMethod.Post, BffPaths.Logout);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<LogoutResponse>(TestContext.Current.CancellationToken)).ShouldNotBeNull().LogoutUrl.ShouldBe("/");
    }

    [Fact]
    public async Task UnknownApiAndBffPaths_Get404ProblemDetails_NeverTheSpa()
    {
        using var session = await Factory.SignInAsync(Personas.Cora);

        using var api = await session.Browser.GetApiAsync("/api/unknown-context/items");
        using var bff = await session.Browser.GetApiAsync("/bff/unknown");

        api.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        api.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        bff.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task HealthProbes_AreAnonymous()
    {
        using var browser = Factory.CreateBrowser();

        using var live = await browser.GetAsync(new Uri("/health/live", UriKind.Relative), TestContext.Current.CancellationToken);

        live.StatusCode.ShouldBe(HttpStatusCode.OK);
    }
}
