using System.Net;
using System.Net.Http.Json;
using System.Text;
using Bff.Tests.Infrastructure;
using CareBridge.Bff.Configuration;
using CareBridge.Bff.Proxy;
using CareBridge.BuildingBlocks.Testing.Auth;
using Microsoft.AspNetCore.Mvc;

namespace Bff.Tests;

/// <summary>
/// The FHIR R4 facade through the BFF (ADR-022, #114): each path of <see cref="FhirRoutes"/> is forwarded to its context
/// unchanged, with a token for that context's audience, under the same session, <c>X-CSRF</c> and 401/404 rules as
/// <c>/api</c>; any other <c>/fhir</c> path is a 404 from the BFF.
/// </summary>
public sealed class FhirRouteTests(BffHost host) : IClassFixture<BffHost>
{
    private const string Bundle = """{"resourceType":"Bundle","type":"transaction"}""";

    [Theory]
    [InlineData("POST", "/fhir/r4/Bundle")]
    [InlineData("POST", "/fhir/r4")]
    [InlineData("GET", "/fhir/r4/metadata")]
    [InlineData("GET", "/fhir/r4/metadata?_format=json")]
    public async Task AFhirPath_IsForwardedUnchanged_WithABearerForItsContext(string method, string pathAndQuery)
    {
        using var session = await host.Factory.SignInAsync(Personas.Cora);
        using var content = method == "POST" ? FhirJson(Bundle) : null;

        using var response = await session.Browser.SendApiAsync(new HttpMethod(method), pathAndQuery, content);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var echo = await response.ReadEchoAsync();
        echo.Method.ShouldBe(method);
        (echo.Path + echo.Query).ShouldBe(pathAndQuery);
        echo.Audience.ShouldBe(BffFactory.ContextAudience);
        echo.Subject.ShouldBe(Personas.Cora.Subject);
        echo.Header("Cookie").ShouldBeNull();
        echo.Header("X-CSRF").ShouldBeNull();
    }

    [Fact]
    public async Task AFhirBody_ReachesTheContext_AsSent()
    {
        using var session = await host.Factory.SignInAsync(Personas.Cora);
        using var content = FhirJson(Bundle);

        using var response = await session.Browser.SendApiAsync(HttpMethod.Post, "/fhir/r4/Bundle", content);

        var echo = await response.ReadEchoAsync();
        echo.Header("Content-Type").ShouldNotBeNull().ShouldStartWith("application/fhir+json");
        echo.BodyLength.ShouldBe(Encoding.UTF8.GetByteCount(Bundle));
    }

    [Fact]
    public async Task AFhirRequestWithoutTheCsrfHeader_Gets401_AndIsNotForwarded()
    {
        using var session = await host.Factory.SignInAsync(Personas.Cora);
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri("/fhir/r4/Bundle", UriKind.Relative)) { Content = FhirJson(Bundle) };

        using var response = await session.Browser.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await ReadProblemAsync(response)).Title.ShouldBe("Missing anti-forgery header");
    }

    [Fact]
    public async Task AFhirRequestWithoutASession_Gets401_NotARedirect()
    {
        using var browser = host.Factory.CreateBrowser();

        using var response = await browser.SendApiAsync(HttpMethod.Post, "/fhir/r4/Bundle", FhirJson(Bundle));

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
    }

    [Theory]
    [InlineData("GET", "/fhir/r4/Patient/PT-0091001")]
    [InlineData("GET", "/fhir/r4/CarePlan")]
    [InlineData("GET", "/fhir/r5/metadata")]
    [InlineData("GET", "/fhir")]
    [InlineData("POST", "/fhir/r4/Bundle/extra")]
    public async Task AFhirPathNoRouteClaims_Gets404ProblemDetails_NotTheSpa(string method, string path)
    {
        using var session = await host.Factory.SignInAsync(Personas.Cora);

        using var response = await session.Browser.SendApiAsync(new HttpMethod(method), path);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
    }

    [Fact]
    public void TheRouteTable_HasEachFhirRoute_OnlyForAConfiguredContext()
    {
        var withContext = new BffOptions();
        withContext.Contexts["care-management"] = new BffContextOptions { Address = "https://care-management.internal" };
        var withoutContext = new BffOptions();
        withoutContext.Contexts["monitoring"] = new BffContextOptions { Address = "https://monitoring.internal" };

        var (routes, _) = ProxyRoutes.Build(withContext);
        var (otherRoutes, _) = ProxyRoutes.Build(withoutContext);

        var fhir = routes.Where(route => route.Match.Path!.StartsWith(FhirRoutes.Base, StringComparison.Ordinal)).ToList();
        fhir.Select(route => route.Match.Path).ShouldBe(["/fhir/r4", "/fhir/r4/metadata", "/fhir/r4/Bundle"]);
        fhir.ShouldAllBe(route => route.ClusterId == "context-care-management" && route.AuthorizationPolicy == "default");
        fhir.ShouldAllBe(route => route.Metadata![ProxyRoutes.AudienceMetadata] == "carebridge-care-management");
        routes.Select(route => route.RouteId).ShouldBeUnique();
        otherRoutes.ShouldNotContain(route => route.Match.Path!.StartsWith(FhirRoutes.Base, StringComparison.Ordinal));
    }

    private static StringContent FhirJson(string json) => new(json, Encoding.UTF8, "application/fhir+json");

    private static async Task<ProblemDetails> ReadProblemAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<ProblemDetails>(TestContext.Current.CancellationToken)).ShouldNotBeNull();
}
