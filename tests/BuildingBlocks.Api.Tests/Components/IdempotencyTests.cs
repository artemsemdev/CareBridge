using System.Net;
using System.Net.Http.Json;
using System.Text;
using BuildingBlocks.Api.SampleApi.Widgets;
using BuildingBlocks.Api.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace BuildingBlocks.Api.Tests.Components;

/// <summary>The <c>Idempotency-Key</c> endpoint filter: replay, mismatch, missing and malformed keys, scoping.</summary>
public sealed class IdempotencyTests
{
    private const string Widgets = "/api/v1/widgets";

    [Fact]
    public async Task SameKeyAndBody_ReplaysTheFirstResponseWithoutRunningTheHandlerAgain()
    {
        await using var factory = new SampleApiFactory();
        using var client = factory.CreateClient();
        var store = factory.Services.GetRequiredService<WidgetStore>();
        var body = new { name = "Thermometer", code = "ID-REPLAY", quantity = 4 };

        using var first = await PostJsonAsync(client, Widgets, body, key: "replay-key-1");
        using var second = await PostJsonAsync(client, Widgets, body, key: "replay-key-1");

        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        second.StatusCode.ShouldBe(HttpStatusCode.Created);
        second.Headers.Location.ShouldBe(first.Headers.Location);
        second.Headers.GetValues("Idempotent-Replayed").ShouldBe(["true"]);
        first.Headers.Contains("Idempotent-Replayed").ShouldBeFalse();
        second.Content.Headers.ContentType?.MediaType.ShouldBe("application/json");
        (await ReadAsync(second)).ShouldBe(await ReadAsync(first));
        store.CreateCalls.ShouldBe(1);
    }

    [Fact]
    public async Task SameKey_WithDifferentBody_Returns422Problem()
    {
        await using var factory = new SampleApiFactory();
        using var client = factory.CreateClient();

        using var first = await PostJsonAsync(client, Widgets, new { name = "Cuff", code = "ID-A", quantity = 1 }, key: "mismatch-key");
        using var second = await PostJsonAsync(client, Widgets, new { name = "Cuff", code = "ID-B", quantity = 1 }, key: "mismatch-key");

        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        var problem = await Problem.ReadAsync(second, HttpStatusCode.UnprocessableEntity, Widgets);
        problem.Detail!.ShouldContain("different request");
        factory.Services.GetRequiredService<WidgetStore>().CreateCalls.ShouldBe(1);
    }

    [Fact]
    public async Task OptionalKey_WhenMissing_RunsEveryRequest()
    {
        await using var factory = new SampleApiFactory();
        using var client = factory.CreateClient();

        using var first = await PostJsonAsync(client, Widgets, new { name = "Strip", code = "ID-N1", quantity = 1 }, key: null);
        using var second = await PostJsonAsync(client, Widgets, new { name = "Strip", code = "ID-N2", quantity = 1 }, key: null);

        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        second.StatusCode.ShouldBe(HttpStatusCode.Created);
        factory.Services.GetRequiredService<WidgetStore>().CreateCalls.ShouldBe(2);
    }

    [Fact]
    public async Task RequiredKey_WhenMissing_Returns400ValidationProblem()
    {
        await using var factory = new SampleApiFactory();
        using var client = factory.CreateClient();
        var number = await ProblemDetailsTests.CreateWidgetAsync(client);
        var route = $"{Widgets}/{number}/archive";

        using var response = await client.PostAsync(route, content: null, TestContext.Current.CancellationToken);

        var problem = await Problem.ReadAsync(response, HttpStatusCode.BadRequest, route);
        problem.Errors.ShouldContainKey("Idempotency-Key");
    }

    [Theory]
    [InlineData("has space")]
    [InlineData("non-ascii-é")]
    public async Task MalformedKey_Returns400ValidationProblem(string key)
    {
        await using var factory = new SampleApiFactory();
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, Widgets)
        {
            Content = JsonContent.Create(new { name = "Lancet", code = "ID-M", quantity = 1 }),
        };
        request.Headers.TryAddWithoutValidation("Idempotency-Key", Encoding.Latin1.GetString(Encoding.UTF8.GetBytes(key)));

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        var problem = await Problem.ReadAsync(response, HttpStatusCode.BadRequest, Widgets);
        problem.Errors.ShouldContainKey("Idempotency-Key");
    }

    [Fact]
    public async Task TooLongKey_Returns400ValidationProblem()
    {
        await using var factory = new SampleApiFactory();
        using var client = factory.CreateClient();

        using var response = await PostJsonAsync(
            client, Widgets, new { name = "Lancet", code = "ID-L", quantity = 1 }, key: new string('k', 256));

        await Problem.ReadAsync(response, HttpStatusCode.BadRequest, Widgets);
    }

    [Fact]
    public async Task SameKey_OnDifferentEndpoints_IsIndependent()
    {
        await using var factory = new SampleApiFactory();
        using var client = factory.CreateClient();

        using var created = await PostJsonAsync(client, Widgets, new { name = "Pump", code = "ID-S", quantity = 1 }, key: "shared-key");
        var widget = await created.Content.ReadFromJsonAsync<WidgetResponse>(TestContext.Current.CancellationToken);
        using var archived = await ProblemDetailsTests.PostWithKeyAsync(client, $"{Widgets}/{widget!.Number}/archive", "shared-key");

        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        archived.StatusCode.ShouldBe(HttpStatusCode.OK);
        archived.Headers.Contains("Idempotent-Replayed").ShouldBeFalse();
    }

    [Fact]
    public async Task ArchiveReplay_ReturnsTheStoredSuccessInsteadOf409()
    {
        await using var factory = new SampleApiFactory();
        using var client = factory.CreateClient();
        var number = await ProblemDetailsTests.CreateWidgetAsync(client);
        var route = $"{Widgets}/{number}/archive";

        using var first = await ProblemDetailsTests.PostWithKeyAsync(client, route, "archive-once");
        using var retry = await ProblemDetailsTests.PostWithKeyAsync(client, route, "archive-once");

        first.StatusCode.ShouldBe(HttpStatusCode.OK);
        retry.StatusCode.ShouldBe(HttpStatusCode.OK);
        retry.Headers.Contains("Idempotent-Replayed").ShouldBeTrue();
    }

    private static async Task<HttpResponseMessage> PostJsonAsync(HttpClient client, string route, object body, string? key)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, route) { Content = JsonContent.Create(body) };
        if (key is not null)
        {
            request.Headers.Add("Idempotency-Key", key);
        }

        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static Task<string> ReadAsync(HttpResponseMessage response) =>
        response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
}
