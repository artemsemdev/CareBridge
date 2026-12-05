using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Bff.Tests.Infrastructure;
using CareBridge.Bff;
using CareBridge.Bff.Authentication;
using CareBridge.Bff.Configuration;
using CareBridge.Bff.Demo;
using CareBridge.Bff.Endpoints;
using CareBridge.BuildingBlocks.Testing.Auth;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Bff.Tests;

/// <summary>
/// The one-click demo sign-in (#100) with <c>Bff:DemoSignIn:Enabled</c> on: the BFF fills in the identity provider's
/// login form itself, the browser gets back only its own callback URL, and the session is the one of a normal sign-in.
/// </summary>
public sealed class DemoSignInTests(DemoSignInTests.DemoSignInHost host) : IClassFixture<DemoSignInTests.DemoSignInHost>
{
    private BffFactory Factory => host.Factory;

    [Fact]
    public void TheDemoPaths_AreTheOnlyAnonymousEndpointsItAdds()
    {
        string[] demoPaths = [BffPaths.DemoPersonas, BffPaths.DemoSignIn];
        var allowList = EndpointAuthorizationTests.AnonymousAllowList.Select(RouteTemplates.Normalize).ToList();
        var anonymous = EndpointAuthorizationAudit.Discover(Factory.Services)
            .Where(endpoint => endpoint.AllowsAnonymous)
            .Select(endpoint => endpoint.Route)
            .Distinct()
            .ToList();

        anonymous.ShouldContain(demoPaths[0]);
        anonymous.ShouldContain(demoPaths[1]);
        anonymous.Except(demoPaths).ShouldAllBe(route => allowList.Contains(route));
    }

    [Fact]
    public async Task Personas_ListsTheConfiguredKeys_AndNoUserNameOrPassword()
    {
        using var browser = Factory.CreateBrowser();

        using var response = await browser.GetApiAsync(BffPaths.DemoPersonas);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        body.ShouldNotContain(host.CoraPassword);
        body.ShouldNotContain("dr.lee");
        (await response.Content.ReadFromJsonAsync<DemoPersonasResponse>(TestContext.Current.CancellationToken)).ShouldNotBeNull()
            .Personas.ShouldBe(["cora", "dr-lee", "omar"]);
    }

    [Fact]
    public async Task SignIn_FillsInTheLoginFormOnTheServer_AndTheBrowserOnlyFollowsTheCallback()
    {
        var formSignIns = host.Provider.FormSignIns.Count;
        using var browser = Factory.CreateBrowser();

        using var response = await browser.SendApiAsync(HttpMethod.Post, BffPaths.DemoSignIn, JsonContent.Create(new { persona = "dr-lee", returnUrl = "/alerts" }));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.Location.ShouldBeNull();
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        body.ShouldNotMatch(JwtShape.Pattern);
        body.ShouldNotContain(host.DrLeePassword);

        // The password went to the identity provider's form, with the persona in login_hint, from the BFF.
        host.Provider.FormSignIns.Count.ShouldBe(formSignIns + 1);
        host.Provider.FormSignIns.Last().ShouldBe("dr.lee");
        host.Provider.LoginHints.ShouldContain("dr.lee");

        // The answer sets the sign-in's correlation and nonce cookies, and no session yet.
        var cookies = response.Headers.GetValues("Set-Cookie").ToList();
        cookies.ShouldContain(cookie => cookie.StartsWith(BffAuthenticationExtensions.CorrelationCookiePrefix, StringComparison.Ordinal));
        cookies.ShouldContain(cookie => cookie.StartsWith(BffAuthenticationExtensions.NonceCookiePrefix, StringComparison.Ordinal));
        cookies.ShouldNotContain(cookie => cookie.StartsWith(BffAuthenticationExtensions.SessionCookieName, StringComparison.Ordinal));

        var redirectUrl = (await response.Content.ReadFromJsonAsync<DemoSignInResponse>(TestContext.Current.CancellationToken)).ShouldNotBeNull().RedirectUrl;
        redirectUrl.ShouldStartWith($"{BffPaths.SignInCallback}?");
        var query = QueryHelpers.ParseQuery(new Uri(BffFactory.BaseAddress, redirectUrl).Query);
        query.ShouldContainKey("code");
        query.ShouldContainKey("state");

        // The browser follows it: the OIDC handler checks state, nonce and PKCE and creates the session as always.
        using var callback = await browser.GetAsync(new Uri(redirectUrl, UriKind.Relative), TestContext.Current.CancellationToken);
        callback.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        callback.Headers.Location.ShouldNotBeNull().ToString().ShouldBe("/alerts");

        using var user = await browser.GetApiAsync(BffPaths.User);
        user.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await user.Content.ReadFromJsonAsync<BffUserResponse>(TestContext.Current.CancellationToken)).ShouldNotBeNull()
            .Sub.ShouldBe(Personas.DrLee.Subject);
    }

    [Fact]
    public async Task SignIn_WithoutTheAntiForgeryHeader_Is401_AndReachesNoIdentityProvider()
    {
        var hints = host.Provider.LoginHints.Count;
        using var browser = Factory.CreateBrowser();

        using var response = await browser.PostAsync(
            new Uri(BffPaths.DemoSignIn, UriKind.Relative),
            JsonContent.Create(new { persona = "cora" }),
            TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        host.Provider.LoginHints.Count.ShouldBe(hints);
    }

    [Theory]
    [InlineData("ava")]
    [InlineData("CORA")]
    [InlineData("")]
    public async Task SignIn_AsAPersonaThatIsNotConfigured_Is400(string persona)
    {
        using var browser = Factory.CreateBrowser();

        using var response = await browser.SendApiAsync(HttpMethod.Post, BffPaths.DemoSignIn, JsonContent.Create(new { persona }));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
    }

    [Theory]
    [InlineData("https://evil.example/phish")]
    [InlineData("//evil.example/phish")]
    public async Task SignIn_IgnoresANonLocalReturnUrl_AndReturnsToTheRoot(string returnUrl)
    {
        using var browser = Factory.CreateBrowser();

        using var response = await browser.SendApiAsync(HttpMethod.Post, BffPaths.DemoSignIn, JsonContent.Create(new { persona = "cora", returnUrl }));
        var redirectUrl = (await response.Content.ReadFromJsonAsync<DemoSignInResponse>(TestContext.Current.CancellationToken)).ShouldNotBeNull().RedirectUrl;
        using var callback = await browser.GetAsync(new Uri(redirectUrl, UriKind.Relative), TestContext.Current.CancellationToken);

        callback.Headers.Location.ShouldNotBeNull().ToString().ShouldBe("/");
    }

    [Fact]
    public async Task SignIn_WhenTheIdentityProviderRefusesThePassword_Is502_AndCreatesNoSession()
    {
        var sessions = await Factory.CountSessionsAsync();
        using var browser = Factory.CreateBrowser();

        // Omar's configured password is not the one the identity provider knows.
        using var response = await browser.SendApiAsync(HttpMethod.Post, BffPaths.DemoSignIn, JsonContent.Create(new { persona = "omar" }));

        response.StatusCode.ShouldBe(HttpStatusCode.BadGateway);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldNotContain("redirectUrl");
        (await Factory.CountSessionsAsync()).ShouldBe(sessions);
    }

    [Fact]
    public async Task SignIn_WhileSignedIn_Is409()
    {
        using var browser = Factory.CreateBrowser();
        using (var first = await browser.SendApiAsync(HttpMethod.Post, BffPaths.DemoSignIn, JsonContent.Create(new { persona = "cora" })))
        {
            var redirectUrl = (await first.Content.ReadFromJsonAsync<DemoSignInResponse>(TestContext.Current.CancellationToken)).ShouldNotBeNull().RedirectUrl;
            using var callback = await browser.GetAsync(new Uri(redirectUrl, UriKind.Relative), TestContext.Current.CancellationToken);
            callback.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        }

        using var second = await browser.SendApiAsync(HttpMethod.Post, BffPaths.DemoSignIn, JsonContent.Create(new { persona = "dr-lee" }));

        second.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task TheNormalLogin_SendsNoLoginHint_EvenWhenAskedForOne()
    {
        using var browser = Factory.CreateBrowser();

        using var response = await browser.GetAsync(new Uri("/bff/login?returnUrl=/&login_hint=cora&persona=cora", UriKind.Relative), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Found);
        QueryHelpers.ParseQuery(response.Headers.Location.ShouldNotBeNull().Query).ShouldNotContainKey("login_hint");
    }

    /// <summary>
    /// A BFF in Development with the demo sign-in on for Cora, Dr. Lee and Omar, in front of a provider with a login form.
    /// The passwords are generated per fixture; Omar's in the BFF is not the one the provider accepts.
    /// </summary>
    public sealed class DemoSignInHost : BffHost
    {
        public string CoraPassword { get; } = NewPassword();

        public string DrLeePassword { get; } = NewPassword();

        protected override string HostEnvironment => Environments.Development;

        protected override IReadOnlyDictionary<string, string?> Settings => new Dictionary<string, string?>
        {
            ["Bff:DemoSignIn:Enabled"] = "true",
            ["Bff:DemoSignIn:Personas:cora:UserName"] = "cora",
            ["Bff:DemoSignIn:Personas:cora:Password"] = CoraPassword,
            ["Bff:DemoSignIn:Personas:dr-lee:UserName"] = "dr.lee",
            ["Bff:DemoSignIn:Personas:dr-lee:Password"] = DrLeePassword,
            ["Bff:DemoSignIn:Personas:omar:UserName"] = "omar",
            ["Bff:DemoSignIn:Personas:omar:Password"] = NewPassword(),
        };

        public override async ValueTask InitializeAsync()
        {
            await base.InitializeAsync();
            Provider.LoginFormAccounts = new Dictionary<string, (Persona User, string Password)>(StringComparer.Ordinal)
            {
                ["cora"] = (Personas.Cora, CoraPassword),
                ["dr.lee"] = (Personas.DrLee, DrLeePassword),
                ["omar"] = (Personas.Omar, NewPassword()),
            };
        }

        private static string NewPassword() => WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(18));
    }
}

/// <summary>
/// The demo sign-in switched off (#100), the default: its paths do not exist, not even with persona passwords configured,
/// and nothing reaches the identity provider.
/// </summary>
public sealed class DemoSignInOffTests(DemoSignInOffTests.DemoSignInOffHost host) : IClassFixture<DemoSignInOffTests.DemoSignInOffHost>
{
    private BffFactory Factory => host.Factory;

    [Fact]
    public async Task SignIn_DoesNotExist_ForAnAnonymousVisitor_AndReachesNoIdentityProvider()
    {
        var authorizations = host.Provider.AuthorizationScopes.Count;
        var sessions = await Factory.CountSessionsAsync();
        using var browser = Factory.CreateBrowser();

        using var response = await browser.SendApiAsync(HttpMethod.Post, BffPaths.DemoSignIn, JsonContent.Create(new { persona = "cora", returnUrl = "/" }));

        // The /bff catch-all: 401 before a sign-in, as for any path that needs a session.
        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        response.Headers.TryGetValues("Set-Cookie", out var cookies).ShouldBeFalse(string.Join(", ", cookies ?? []));
        host.Provider.AuthorizationScopes.Count.ShouldBe(authorizations);
        host.Provider.LoginHints.ShouldAllBe(hint => hint == null);
        host.Provider.FormSignIns.ShouldBeEmpty();
        (await Factory.CountSessionsAsync()).ShouldBe(sessions);
    }

    [Fact]
    public async Task Personas_DoesNotExist_ForAnAnonymousVisitor()
    {
        using var browser = Factory.CreateBrowser();

        using var response = await browser.GetApiAsync(BffPaths.DemoPersonas);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ThePaths_Are404_ForASignedInUser()
    {
        using var session = await Factory.SignInAsync(Personas.Cora);

        using var personas = await session.Browser.GetApiAsync(BffPaths.DemoPersonas);
        using var signIn = await session.Browser.SendApiAsync(HttpMethod.Post, BffPaths.DemoSignIn, JsonContent.Create(new { persona = "cora" }));

        personas.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        signIn.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    /// <summary>
    /// The demo sign-in off (the default), in Development, with persona accounts configured anyway: the flag alone decides.
    /// </summary>
    public sealed class DemoSignInOffHost : BffHost
    {
        protected override string HostEnvironment => Environments.Development;

        protected override IReadOnlyDictionary<string, string?> Settings => new Dictionary<string, string?>
        {
            ["Bff:DemoSignIn:Personas:cora:UserName"] = "cora",
            ["Bff:DemoSignIn:Personas:cora:Password"] = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(18)),
        };
    }
}

/// <summary>The start-up checks of the demo sign-in (#100): Development and Keycloak only, every persona complete.</summary>
public sealed class DemoSignInValidationTests
{
    [Fact]
    public void Off_PassesAnywhere_WithoutPersonas()
    {
        Validate(new BffOptions(), Environments.Production).Succeeded.ShouldBeTrue();
    }

    [Fact]
    public void On_InDevelopment_WithKeycloakAndCompletePersonas_Passes()
    {
        Validate(DemoOptions(), Environments.Development).Succeeded.ShouldBeTrue();
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    [InlineData("Testing")]
    public void On_OutsideDevelopment_Fails(string environment)
    {
        Validate(DemoOptions(), environment).FailureMessage.ShouldNotBeNull().ShouldContain("Development");
    }

    [Fact]
    public void On_WithEntraExternalId_Fails()
    {
        var options = DemoOptions();
        options.IdentityProvider = BffIdentityProvider.EntraExternalId;

        Validate(options, Environments.Development).FailureMessage.ShouldNotBeNull().ShouldContain("Keycloak");
    }

    [Fact]
    public void On_WithoutPersonas_Fails()
    {
        var options = DemoOptions();
        options.DemoSignIn.Personas.Clear();

        Validate(options, Environments.Development).Failed.ShouldBeTrue();
    }

    [Theory]
    [InlineData("cora", null, true)]
    [InlineData("cora", "cora", false)]
    [InlineData("Dr_Lee", "dr.lee", true)]
    public void On_WithAnIncompleteOrBadlyNamedPersona_Fails(string key, string? userName, bool hasPassword)
    {
        var options = DemoOptions();
        options.DemoSignIn.Personas.Clear();
        options.DemoSignIn.Personas[key] = new BffDemoPersonaOptions { UserName = userName, Password = hasPassword ? NewPassword() : null };

        Validate(options, Environments.Development).Failed.ShouldBeTrue();
    }

    [Fact]
    public async Task TheBff_DoesNotStart_WithTheDemoSignInOnInProduction()
    {
        await using var provider = await FakeOidcProvider.StartAsync();
        await using var echo = await EchoApi.StartAsync();
        await using var factory = new BffFactory(
            provider,
            echo,
            new Dictionary<string, string?>
            {
                ["Bff:DemoSignIn:Enabled"] = "true",
                ["Bff:DemoSignIn:Personas:cora:UserName"] = "cora",
                ["Bff:DemoSignIn:Personas:cora:Password"] = NewPassword(),
            });

        var failure = Should.Throw<OptionsValidationException>(() => factory.Server);

        failure.Message.ShouldContain("Bff:DemoSignIn:Enabled");
    }

    private static BffOptions DemoOptions()
    {
        var options = new BffOptions { DemoSignIn = { Enabled = true } };
        options.DemoSignIn.Personas["cora"] = new BffDemoPersonaOptions { UserName = "cora", Password = NewPassword() };
        options.DemoSignIn.Personas["dr-lee"] = new BffDemoPersonaOptions { UserName = "dr.lee", Password = NewPassword() };
        return options;
    }

    private static string NewPassword() => WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(18));

    private static ValidateOptionsResult Validate(BffOptions options, string environment) =>
        new BffDemoSignInValidator(new FixedEnvironment(environment)).Validate(name: null, options);

    private sealed class FixedEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;

        public string ApplicationName { get; set; } = "CareBridge.Bff";

        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
