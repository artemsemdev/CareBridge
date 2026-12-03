using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using BuildingBlocks.Api.Tests.Infrastructure;
using CareBridge.BuildingBlocks.Api.Concurrency;
using Microsoft.AspNetCore.Http;

namespace BuildingBlocks.Api.Tests.Components;

/// <summary>
/// Entity tags and <c>If-Match</c> (optimistic concurrency): <c>WithEntityTag</c>, <c>RequireIfMatch</c> (428 before
/// the handler), <c>CheckIfMatch</c> (strong comparison, <c>*</c>, unparseable values) and the idempotent replay of an
/// <c>ETag</c>.
/// </summary>
public sealed class ConditionalRequestTests
{
    private const string Widgets = "/api/v1/widgets";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Create_AndGet_ReturnTheVersionAsAStrongETag()
    {
        await using var factory = new SampleApiFactory();
        using var client = factory.CreateClient();

        using var created = await CreateAsync(client, "ET-GET");
        using var read = await client.GetAsync(created.Headers.Location, CancellationToken);

        created.Headers.ETag.ShouldBe(new EntityTagHeaderValue("\"1\""));
        read.Headers.ETag.ShouldBe(created.Headers.ETag);
    }

    [Fact]
    public async Task ConditionalUpdate_WithTheCurrentETag_AppliesTheChangeAndReturnsTheNewETag()
    {
        await using var factory = new SampleApiFactory();
        using var client = factory.CreateClient();
        using var created = await CreateAsync(client, "ET-OK");

        using var renamed = await RenameAsync(client, created.Headers.Location!, created.Headers.ETag!.ToString());

        renamed.StatusCode.ShouldBe(HttpStatusCode.OK);
        renamed.Headers.ETag.ShouldBe(new EntityTagHeaderValue("\"2\""));
    }

    [Fact]
    public async Task ConditionalUpdate_WithoutIfMatch_Returns428BeforeTheHandlerRuns()
    {
        await using var factory = new SampleApiFactory();
        using var client = factory.CreateClient();
        using var created = await CreateAsync(client, "ET-428");

        using var response = await RenameAsync(client, created.Headers.Location!, ifMatch: null);

        var problem = await Problem.ReadAsync(response, (HttpStatusCode)StatusCodes.Status428PreconditionRequired, $"{created.Headers.Location}/rename");
        problem.Detail!.ShouldContain("If-Match");
        using var read = await client.GetAsync(created.Headers.Location, CancellationToken);
        read.Headers.ETag.ShouldBe(created.Headers.ETag, "nothing changed");
    }

    [Theory]
    [InlineData("\"7\"")]
    [InlineData("W/\"1\"")]
    [InlineData("not-an-entity-tag")]
    public async Task ConditionalUpdate_WithAnotherWeakOrUnparseableETag_Returns412(string ifMatch)
    {
        await using var factory = new SampleApiFactory();
        using var client = factory.CreateClient();
        using var created = await CreateAsync(client, "ET-412");

        using var response = await RenameAsync(client, created.Headers.Location!, ifMatch);

        await Problem.ReadAsync(response, HttpStatusCode.PreconditionFailed, $"{created.Headers.Location}/rename");
        response.Headers.ETag.ShouldBe(created.Headers.ETag, "the 412 carries the current version");
    }

    [Theory]
    [InlineData("*")]
    [InlineData("\"9\", \"1\"")]
    public async Task ConditionalUpdate_WithAnyOrAListContainingTheCurrentETag_AppliesTheChange(string ifMatch)
    {
        await using var factory = new SampleApiFactory();
        using var client = factory.CreateClient();
        using var created = await CreateAsync(client, "ET-ANY");

        using var response = await RenameAsync(client, created.Headers.Location!, ifMatch);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task IdempotentReplay_ReturnsTheETagOfTheFirstResponse()
    {
        await using var factory = new SampleApiFactory();
        using var client = factory.CreateClient();
        using var first = await CreateAsync(client, "ET-REPLAY", key: "etag-replay");
        using var renamed = await RenameAsync(client, first.Headers.Location!, first.Headers.ETag!.ToString());
        renamed.StatusCode.ShouldBe(HttpStatusCode.OK);

        using var replay = await CreateAsync(client, "ET-REPLAY", key: "etag-replay");

        replay.Headers.GetValues("Idempotent-Replayed").ShouldBe(["true"]);
        replay.Headers.ETag.ShouldBe(first.Headers.ETag, "the replay is the first response, even after the widget changed");
    }

    [Theory]
    [InlineData(0UL, "\"0\"")]
    [InlineData(4711UL, "\"4711\"")]
    [InlineData(ulong.MaxValue, "\"18446744073709551615\"")]
    public void FromVersion_IsTheDecimalVersionInQuotes(ulong version, string expected) =>
        EntityTags.FromVersion(version).ShouldBe(expected);

    private static async Task<HttpResponseMessage> CreateAsync(HttpClient client, string code, string? key = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Widgets)
        {
            Content = JsonContent.Create(new { name = "Scale", code, quantity = 1 }),
        };
        if (key is not null)
        {
            request.Headers.Add("Idempotency-Key", key);
        }

        var response = await client.SendAsync(request, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return response;
    }

    private static async Task<HttpResponseMessage> RenameAsync(HttpClient client, Uri widget, string? ifMatch)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{widget}/rename")
        {
            Content = JsonContent.Create(new { name = "Renamed scale" }),
        };
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return await client.SendAsync(request, CancellationToken);
    }
}
