using System.Net;
using System.Net.Http.Json;
using Bff.Integration.Tests.Infrastructure;
using Bff.Tests.Infrastructure;
using CareBridge.Bff;
using CareBridge.Bff.Demo;
using CareBridge.Bff.Endpoints;
using CareBridge.Bff.Persistence;
using CareBridge.BuildingBlocks.Security;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Bff.Integration.Tests;

/// <summary>
/// The acceptance criteria of #49 against Keycloak and PostgreSQL: each persona signs in through <c>/bff/login</c>,
/// Keycloak's form and <c>/signin-oidc</c>; <c>/bff/user</c> shows its role and permissions; a proxied call carries a
/// token exchanged for the context's audience; logout removes the session and ends it at Keycloak.
/// </summary>
public sealed class BffKeycloakTests(BffWithKeycloakFixture fixture) : IClassFixture<BffWithKeycloakFixture>
{
    /// <summary>Gets the Keycloak user name of each persona and its key in <see cref="Personas"/>.</summary>
    public static TheoryData<string, string> PersonaLogins => new()
    {
        { "cora", Personas.Cora.Key },
        { "dr.lee", Personas.DrLee.Key },
        { "omar", Personas.Omar.Key },
        { "ava", Personas.Ava.Key },
    };

    [IntegrationTheory]
    [MemberData(nameof(PersonaLogins))]
    public async Task Persona_SignsInThroughTheBff_AndUserShowsItsRoleAndPermissions(string userName, string personaKey)
    {
        var persona = Personas.ByKey(personaKey);

        using var session = await fixture.SignInAsync(userName, "/cases");

        session.Callback.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        session.Callback.Headers.Location.ShouldNotBeNull().ToString().ShouldBe("/cases");
        session.Callback.Headers.GetValues("Set-Cookie").ShouldContain(cookie => cookie.StartsWith("__Host-carebridge-session=", StringComparison.Ordinal));

        using var response = await session.Browser.GetApiAsync(BffPaths.User);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldNotMatch(JwtShape.Pattern);
        var user = (await response.Content.ReadFromJsonAsync<BffUserResponse>(TestContext.Current.CancellationToken)).ShouldNotBeNull();
        var permissions = RolePermissions.For([persona.Role]);
        permissions.ShouldNotBeEmpty();
        user.ShouldSatisfyAllConditions(
            () => user.Sub.ShouldBe(persona.Subject),
            () => user.Name.ShouldBe(persona.DisplayName),
            () => user.Roles.ShouldBe([persona.Role]),
            () => user.Permissions.ShouldBe(permissions));
    }

    [IntegrationTheory]
    [InlineData("care-management", "carebridge-care-management")]
    [InlineData("audit", "carebridge-audit")]
    public async Task AProxiedCall_CarriesATokenExchangedForTheContextAudience(string context, string audience)
    {
        using var session = await fixture.SignInAsync("dr.lee");

        using var response = await session.Browser.GetApiAsync($"/api/{context}/items?page=1");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var echo = await response.ReadEchoAsync();
        echo.ShouldSatisfyAllConditions(
            () => echo.Path.ShouldBe("/api/items"),
            () => echo.Audience.ShouldBe(audience),
            () => echo.Subject.ShouldBe(Personas.DrLee.Subject),
            () => echo.Header("Cookie").ShouldBeNull());
    }

    [IntegrationFact]
    public async Task Logout_RemovesTheSessionRow_AndEndsTheKeycloakSession()
    {
        var ct = TestContext.Current.CancellationToken;
        using var session = await fixture.SignInAsync("omar");
        var sessionsBefore = await CountSessionsAsync();

        using var logout = await session.Browser.SendApiAsync(HttpMethod.Post, BffPaths.Logout);
        var logoutUrl = (await logout.Content.ReadFromJsonAsync<LogoutResponse>(ct)).ShouldNotBeNull().LogoutUrl;
        (await CountSessionsAsync()).ShouldBe(sessionsBefore - 1);

        using var user = await session.Browser.GetApiAsync(BffPaths.User);
        user.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        using var endSession = await session.Browser.GetAsync(new Uri(logoutUrl, UriKind.Relative), ct);
        endSession.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var keycloakLogout = endSession.Headers.Location.ShouldNotBeNull();
        keycloakLogout.AbsolutePath.ShouldEndWith("/protocol/openid-connect/logout");

        // Keycloak accepts the ID token hint and the registered post-logout redirect URI, and sends the browser back.
        using var keycloak = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
        using var back = await keycloak.GetAsync(keycloakLogout, ct);
        back.StatusCode.ShouldBe(HttpStatusCode.Found);
        back.Headers.Location.ShouldNotBeNull().GetLeftPart(UriPartial.Path)
            .ShouldBe(new Uri(BffWithKeycloakFixture.BffUrl, BffPaths.SignOutCallback).ToString());
    }

    [IntegrationFact]
    public async Task TheSessionStore_AndTheDataProtectionKeys_LiveInPostgres()
    {
        using var session = await fixture.SignInAsync("ava");

        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BffDbContext>();
        var ct = TestContext.Current.CancellationToken;
        (await db.UserSessions.AnyAsync(row => row.Subject == Personas.Ava.Subject, ct)).ShouldBeTrue();
        (await db.DataProtectionKeys.CountAsync(ct)).ShouldBeGreaterThan(0);
        (await db.Database.GetPendingMigrationsAsync(ct)).ShouldBeEmpty();
        db.Database.HasPendingModelChanges().ShouldBeFalse("every model change has a migration");
    }

    [IntegrationTheory]
    [MemberData(nameof(PersonaLogins))]
    public async Task DemoSignIn_SignsThePersonaInThroughKeycloaksLoginForm_WithoutAPasswordOrTokenInTheBrowser(string userName, string personaKey)
    {
        var ct = TestContext.Current.CancellationToken;
        var persona = Personas.ByKey(personaKey);
        using var browser = fixture.DemoFactory.CreateClient(fixture.DemoFactory.ClientOptions);

        // One click on the landing page: the BFF runs the code flow with PKCE (pushed to Keycloak, which offers PAR) and
        // fills in Keycloak's real login form with the persona's generated password.
        using var signIn = await browser.SendApiAsync(
            HttpMethod.Post, BffPaths.DemoSignIn, JsonContent.Create(new { persona = userName.Replace('.', '-'), returnUrl = "/cases" }));
        signIn.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await signIn.Content.ReadAsStringAsync(ct);
        body.ShouldNotMatch(JwtShape.Pattern);
        body.ShouldNotContain(await fixture.GetPasswordAsync(userName));
        var redirectUrl = (await signIn.Content.ReadFromJsonAsync<DemoSignInResponse>(ct)).ShouldNotBeNull().RedirectUrl;
        redirectUrl.ShouldStartWith($"{BffPaths.SignInCallback}?");

        using var callback = await browser.GetAsync(new Uri(redirectUrl, UriKind.Relative), ct);
        callback.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        callback.Headers.Location.ShouldNotBeNull().ToString().ShouldBe("/cases");

        using var user = await browser.GetApiAsync(BffPaths.User);
        user.StatusCode.ShouldBe(HttpStatusCode.OK);
        var shown = (await user.Content.ReadFromJsonAsync<BffUserResponse>(ct)).ShouldNotBeNull();
        shown.Sub.ShouldBe(persona.Subject);
        shown.Roles.ShouldBe([persona.Role]);
    }

    [IntegrationFact]
    public async Task DemoSignIn_DoesNotExist_OnTheBffWithoutTheFlag()
    {
        using var browser = fixture.Factory.CreateClient(fixture.Factory.ClientOptions);

        using var signIn = await browser.SendApiAsync(HttpMethod.Post, BffPaths.DemoSignIn, JsonContent.Create(new { persona = "cora" }));

        signIn.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        signIn.Headers.Contains("Set-Cookie").ShouldBeFalse();
    }

    private async Task<int> CountSessionsAsync()
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<BffDbContext>().UserSessions.CountAsync(TestContext.Current.CancellationToken);
    }
}
