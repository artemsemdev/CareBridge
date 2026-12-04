using System.Net;
using System.Net.Http.Json;
using Bff.Tests.Infrastructure;
using CareBridge.Bff;
using CareBridge.BuildingBlocks.Testing.Auth;
using Microsoft.AspNetCore.Mvc;

namespace Bff.Tests;

/// <summary>
/// The anti-forgery header (ADR-018 §1, RFC 10017): <c>X-CSRF: 1</c> on every <c>/api</c> and <c>/bff</c> request,
/// safe methods included, or <c>401</c>. Only the login and end-session navigations and the OIDC callbacks are exempt.
/// </summary>
public sealed class CsrfTests(BffHost host) : IClassFixture<BffHost>
{
    [Theory]
    [InlineData("GET", "/bff/user")]
    [InlineData("GET", "/api/care-management/items")]
    [InlineData("POST", "/api/care-management/items")]
    [InlineData("GET", "/api/dashboard")]
    [InlineData("POST", "/bff/logout")]
    public async Task ARequestWithoutTheHeader_Gets401_EvenWithAValidSession(string method, string path)
    {
        using var session = await host.Factory.SignInAsync(Personas.Cora);
        var sessions = await host.Factory.CountSessionsAsync();

        using var request = new HttpRequestMessage(new HttpMethod(method), new Uri(path, UriKind.Relative));
        using var response = await session.Browser.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(TestContext.Current.CancellationToken);
        problem.ShouldNotBeNull().Title.ShouldBe("Missing anti-forgery header");
        (await host.Factory.CountSessionsAsync()).ShouldBe(sessions, "a forged logout must not end the session");
    }

    [Theory]
    [InlineData("0")]
    [InlineData("true")]
    [InlineData("1, 1")]
    public async Task AnyOtherHeaderValue_Gets401(string value)
    {
        using var session = await host.Factory.SignInAsync(Personas.Cora);

        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(BffPaths.User, UriKind.Relative));
        request.Headers.TryAddWithoutValidation(BffPaths.CsrfHeader, value);
        using var response = await session.Browser.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task TheLoginNavigation_IsExempt()
    {
        using var browser = host.Factory.CreateBrowser();

        using var response = await browser.GetAsync(new Uri("/bff/login", UriKind.Relative), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Found);
    }

    [Fact]
    public async Task TheEndSessionNavigation_IsExempt()
    {
        using var browser = host.Factory.CreateBrowser();

        using var response = await browser.GetAsync(new Uri("/bff/logout/end-session?handle=unknown", UriKind.Relative), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location.ShouldNotBeNull().ToString().ShouldBe("/");
    }

    [Fact]
    public async Task ALoginNavigation_ThatIsAPost_IsNotExempt()
    {
        using var browser = host.Factory.CreateBrowser();

        using var response = await browser.PostAsync(new Uri("/bff/login", UriKind.Relative), content: null, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }
}
