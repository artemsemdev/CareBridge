using System.Net;
using System.Net.Http.Json;
using BuildingBlocks.Api.SampleApi.Widgets;
using BuildingBlocks.Api.Tests.Infrastructure;
using Microsoft.Extensions.Hosting;

namespace BuildingBlocks.Api.Tests.Components;

/// <summary>404, 409 and 500 responses are RFC 9457 problems with <c>traceId</c> and <c>instance</c>.</summary>
public sealed class ProblemDetailsTests(SampleApiFactory factory) : IClassFixture<SampleApiFactory>
{
    private const string Failure = "/api/v1/diagnostics/failure";

    [Fact]
    public async Task GetWidget_WhenMissing_Returns404Problem()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/v1/widgets/987654", TestContext.Current.CancellationToken);

        var problem = await Problem.ReadAsync(response, HttpStatusCode.NotFound, "/api/v1/widgets/987654");
        problem.Detail.ShouldBe("Widget 987654 does not exist.");
    }

    [Fact]
    public async Task UnknownRoute_Returns404ProblemFromStatusCodePages()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/v1/does-not-exist", TestContext.Current.CancellationToken);

        await Problem.ReadAsync(response, HttpStatusCode.NotFound, "/api/v1/does-not-exist");
    }

    [Fact]
    public async Task ArchiveWidget_Twice_Returns409Problem()
    {
        using var client = factory.CreateClient();
        var number = await CreateWidgetAsync(client);
        var route = $"/api/v1/widgets/{number}/archive";

        using var first = await PostWithKeyAsync(client, route, "archive-1");
        first.StatusCode.ShouldBe(HttpStatusCode.OK);

        using var second = await PostWithKeyAsync(client, route, "archive-2");

        var problem = await Problem.ReadAsync(second, HttpStatusCode.Conflict, route);
        problem.Detail.ShouldBe($"Widget {number} is already archived.");
    }

    [Fact]
    public async Task UnhandledException_OutsideDevelopment_Returns500WithoutExceptionDetails()
    {
        await using var production = new SampleApiFactory { EnvironmentName = Environments.Production };
        using var client = production.CreateClient();

        using var response = await client.GetAsync(Failure, TestContext.Current.CancellationToken);

        var problem = await Problem.ReadAsync(response, HttpStatusCode.InternalServerError, Failure);
        problem.Detail.ShouldBeNull();
        problem.Body.TryGetProperty("exception", out _).ShouldBeFalse();
        problem.Raw.ShouldNotContain(DiagnosticsEndpointGroup.SecretLookingMessage);
        problem.Raw.ShouldNotContain(nameof(InvalidOperationException));
    }

    [Fact]
    public async Task TransientDatabaseFailure_Returns503WithRetryAfter_WithoutExceptionDetails()
    {
        const string route = "/api/v1/diagnostics/database-unavailable";
        await using var production = new SampleApiFactory { EnvironmentName = Environments.Production };
        using var client = production.CreateClient();

        using var response = await client.GetAsync(route, TestContext.Current.CancellationToken);

        var problem = await Problem.ReadAsync(response, HttpStatusCode.ServiceUnavailable, route);
        problem.Title.ShouldBe("Service temporarily unavailable");
        response.Headers.RetryAfter.ShouldNotBeNull().Delta.ShouldBe(TimeSpan.FromSeconds(5));
        problem.Raw.ShouldNotContain(DiagnosticsEndpointGroup.SecretLookingMessage);
    }

    [Fact]
    public async Task UnhandledException_InDevelopment_Returns500WithExceptionDetails()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(Failure, TestContext.Current.CancellationToken);

        var problem = await Problem.ReadAsync(response, HttpStatusCode.InternalServerError, Failure);
        problem.Detail.ShouldBe(DiagnosticsEndpointGroup.SecretLookingMessage);
        problem.Body.GetProperty("exception").GetProperty("type").GetString().ShouldBe(typeof(InvalidOperationException).FullName);
    }

    [Fact]
    public async Task UnhandledException_WhenClientAcceptsHtmlOnly_StillReturnsProblemJson()
    {
        await using var production = new SampleApiFactory { EnvironmentName = Environments.Production };
        using var client = production.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, Failure);
        request.Headers.Accept.ParseAdd("text/html");

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        await Problem.ReadAsync(response, HttpStatusCode.InternalServerError, Failure);
    }

    [Fact]
    public async Task Problem_CarriesTheW3CTraceIdOfTheRequest()
    {
        const string traceId = "0af7651916cd43dd8448eb211c80319c";
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/widgets/424242");
        request.Headers.Add("traceparent", $"00-{traceId}-b7ad6b7169203331-01");

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        var problem = await Problem.ReadAsync(response, HttpStatusCode.NotFound, "/api/v1/widgets/424242");
        problem.TraceId.ShouldBe(traceId);
    }

    internal static async Task<long> CreateWidgetAsync(HttpClient client)
    {
        using var response = await client.PostAsJsonAsync(
            "/api/v1/widgets",
            new { name = "Pulse oximeter", code = $"PD-{Guid.NewGuid():N}", quantity = 2 },
            TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);

        var widget = await response.Content.ReadFromJsonAsync<WidgetResponse>(TestContext.Current.CancellationToken);
        return widget!.Number;
    }

    internal static async Task<HttpResponseMessage> PostWithKeyAsync(HttpClient client, string route, string key)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, route);
        request.Headers.Add("Idempotency-Key", key);
        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }
}
