using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using BuildingBlocks.Api.Tests.Infrastructure;
using Microsoft.Extensions.Hosting;

namespace BuildingBlocks.Api.Tests.OpenApi;

/// <summary>
/// The OpenAPI documents: the build-time files are snapshot-tested with Verify (ADR-019 layer 6, contract), match
/// what the running app serves, and the document and Scalar UI are only served in Development.
/// </summary>
public sealed class OpenApiDocumentTests(SampleApiFactory factory) : IClassFixture<SampleApiFactory>
{
    private static readonly string BuildTimeDirectory = typeof(OpenApiDocumentTests).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == "SampleApiOpenApiDirectory")
        .Value!;

    [Theory]
    [InlineData("v1", "SampleApi.json")]
    [InlineData("v2", "SampleApi_v2.json")]
    public Task BuildTimeDocument_MatchesSnapshot(string documentName, string fileName)
    {
        var json = File.ReadAllText(Path.Combine(BuildTimeDirectory, fileName));

        return Verify(json, extension: "json").UseDirectory("Snapshots").UseParameters(documentName);
    }

    [Theory]
    [InlineData("v1", "SampleApi.json")]
    [InlineData("v2", "SampleApi_v2.json")]
    public async Task BuildTimeDocument_MatchesTheRuntimeDocument(string documentName, string fileName)
    {
        using var client = factory.CreateClient();
        var runtime = await client.GetStringAsync($"/openapi/{documentName}.json", TestContext.Current.CancellationToken);
        var buildTime = await File.ReadAllTextAsync(Path.Combine(BuildTimeDirectory, fileName), TestContext.Current.CancellationToken);

        Normalize(runtime).ShouldBe(Normalize(buildTime));
    }

    [Fact]
    public void BuildTimeDocument_IsOpenApi31WithVersionedPathsOnly()
    {
        using var v1 = JsonDocument.Parse(File.ReadAllText(Path.Combine(BuildTimeDirectory, "SampleApi.json")));
        using var v2 = JsonDocument.Parse(File.ReadAllText(Path.Combine(BuildTimeDirectory, "SampleApi_v2.json")));

        v1.RootElement.GetProperty("openapi").GetString().ShouldStartWith("3.1.");
        v1.RootElement.GetProperty("info").GetProperty("title").GetString().ShouldBe("SampleApi");
        v1.RootElement.GetProperty("paths").EnumerateObject().ShouldAllBe(path => path.Name.StartsWith("/api/v1/"));
        v2.RootElement.GetProperty("paths").EnumerateObject().ShouldAllBe(path => path.Name.StartsWith("/api/v2/"));
    }

    [Theory]
    [InlineData("/openapi/v1.json")]
    [InlineData("/scalar")]
    public async Task Documentation_IsServedInDevelopment(string route)
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(route, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("/openapi/v1.json")]
    [InlineData("/scalar")]
    public async Task Documentation_IsNotServedOutsideDevelopment(string route)
    {
        await using var production = new SampleApiFactory { EnvironmentName = Environments.Production };
        using var client = production.CreateClient();

        using var response = await client.GetAsync(route, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    /// <summary>Drops <c>servers</c>, which only the runtime document has (it reflects the request's host).</summary>
    private static string Normalize(string json)
    {
        var node = JsonNode.Parse(json)!.AsObject();
        node.Remove("servers");
        return node.ToJsonString();
    }
}
