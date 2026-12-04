using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using Insights.Api.Tests.Infrastructure;

namespace Insights.Api.Tests.OpenApi;

/// <summary>
/// The context's published API contract (ADR-019 layer 6): the OpenAPI v1 document the build writes
/// (<c>artifacts/openapi/Insights.json</c>) is committed unchanged as <c>contracts/openapi/insights.v1.json</c>, which
/// the SPA's dashboard and timeline generate their client from (#87, #88). A change to the API fails here until the snapshot is refreshed, locally:
/// <code>CAREBRIDGE_EXPORT_OPENAPI=true dotnet test tests/Insights.Api.Tests --filter "FullyQualifiedName~OpenApiSnapshotTests"</code>
/// On a build server (<c>CI=true</c>) the switch is ignored, so CI only ever compares.
/// </summary>
[Collection(InsightsApiTestGroup.Name)]
public sealed class OpenApiSnapshotTests(InsightsApiFactory factory)
{
    private const string ExportVariable = "CAREBRIDGE_EXPORT_OPENAPI";

    private static readonly string BuildTimePath = Metadata("OpenApiBuildTimeDocument");

    private static readonly string SnapshotPath = Metadata("OpenApiSnapshot");

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    private static bool ExportRequested => IsTrue(Environment.GetEnvironmentVariable(ExportVariable));

    private static bool IsBuildServer => IsTrue(Environment.GetEnvironmentVariable("CI"));

    [Fact]
    public async Task CommittedSnapshot_MatchesTheBuildTimeDocument()
    {
        var buildTime = await File.ReadAllTextAsync(BuildTimePath, CancellationToken);
        if (ExportRequested && !IsBuildServer)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SnapshotPath)!);
            await File.WriteAllTextAsync(SnapshotPath, buildTime.TrimEnd('\n') + "\n", CancellationToken);
        }

        File.Exists(SnapshotPath).ShouldBeTrue($"contracts/openapi/insights.v1.json is missing. Export it with {ExportVariable}=true.");
        var snapshot = await File.ReadAllTextAsync(SnapshotPath, CancellationToken);

        // The snapshot is the document with a final newline (.editorconfig); nothing else may differ.
        snapshot.TrimEnd('\n').ShouldBe(
            buildTime.TrimEnd('\n'),
            $"contracts/openapi/insights.v1.json no longer matches the API. Refresh it locally with '{ExportVariable}=true "
            + "dotnet test tests/Insights.Api.Tests', commit it, and regenerate the SPA client if it uses this context.");
    }

    [Fact]
    public void ExportMode_IsNotUsedOnBuildServers() =>
        (ExportRequested && IsBuildServer).ShouldBeFalse($"{ExportVariable} is a local step. CI must only compare the snapshot, never write it.");

    [Fact]
    public void BuildTimeDocument_IsOpenApi31WithTheInsightsOperations()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(BuildTimePath));
        var root = document.RootElement;

        root.GetProperty("openapi").GetString().ShouldStartWith("3.1.");
        root.GetProperty("info").GetProperty("title").GetString().ShouldBe("Insights");
        var operations = root.GetProperty("paths").EnumerateObject()
            .SelectMany(path => path.Value.EnumerateObject().Select(operation =>
                $"{operation.Name.ToUpperInvariant()} {path.Name} {operation.Value.GetProperty("operationId").GetString()}"))
            .ToList();
        operations.ShouldBe(
            [
                "GET /api/v1/insights/dashboard GetInsightsDashboard",
                "GET /api/v1/insights/cases/{caseId}/timeline GetCaseTimeline",
                "GET /api/v1/insights/alert-stats GetAlertStats",
                "GET /api/v1/insights/task-sla GetTaskSla",
                "GET /api/v1/insights/workload GetWorkload",
            ],
            ignoreOrder: true);
    }

    [Theory]
    [InlineData("/api/v1/insights/dashboard")]
    [InlineData("/api/v1/insights/cases/{caseId}/timeline")]
    [InlineData("/api/v1/insights/alert-stats")]
    [InlineData("/api/v1/insights/task-sla")]
    [InlineData("/api/v1/insights/workload")]
    public void BuildTimeDocument_EveryOperation_HasItsTagAndASuccessExample(string path)
    {
        var operation = JsonNode.Parse(File.ReadAllText(BuildTimePath))!["paths"]![path]!["get"]!;

        operation["tags"]!.AsArray().Select(tag => (string?)tag).ShouldBe(["Insights"]);
        operation["responses"]!["200"]!["content"]!["application/json"]!["example"].ShouldNotBeNull();
    }

    [Theory]
    [InlineData("/api/v1/insights/cases/{caseId}/timeline")]
    [InlineData("/api/v1/insights/alert-stats")]
    [InlineData("/api/v1/insights/task-sla")]
    public void BuildTimeDocument_OperationsWithParameters_DocumentTheValidationProblem(string path) =>
        JsonNode.Parse(File.ReadAllText(BuildTimePath))!["paths"]![path]!["get"]!["responses"]!["400"]!["content"]!["application/problem+json"]!["example"]
            .ShouldNotBeNull();

    [Fact]
    public void BuildTimeDocument_DocumentsTheEnumsAsCamelCaseNames()
    {
        var document = File.ReadAllText(BuildTimePath);
        var example = JsonNode.Parse(document)!["paths"]!["/api/v1/insights/cases/{caseId}/timeline"]!["get"]!["responses"]!["200"]!["content"]!["application/json"]!["example"]!;

        example["items"]![1]!["category"]!.GetValue<string>().ShouldBe("alert");
        example["items"]![1]!["severity"]!.GetValue<string>().ShouldBe("critical");
        document.ShouldContain("\"carePlan\"");
    }

    [IntegrationFact]
    public async Task BuildTimeDocument_MatchesTheRuntimeDocument()
    {
        using var client = factory.CreateClient(Personas.Cora);

        var runtime = await client.GetStringAsync("/openapi/v1.json", CancellationToken);

        Normalize(runtime).ShouldBe(Normalize(await File.ReadAllTextAsync(BuildTimePath, CancellationToken)));
    }

    private static string Metadata(string key) => typeof(OpenApiSnapshotTests).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == key)
        .Value!;

    private static bool IsTrue(string? value) =>
        string.Equals(value, "true", StringComparison.OrdinalIgnoreCase) || value == "1";

    /// <summary>Drops <c>servers</c>, which only the runtime document has (it reflects the request's host).</summary>
    private static string Normalize(string json)
    {
        var node = JsonNode.Parse(json)!.AsObject();
        node.Remove("servers");
        return node.ToJsonString();
    }
}
