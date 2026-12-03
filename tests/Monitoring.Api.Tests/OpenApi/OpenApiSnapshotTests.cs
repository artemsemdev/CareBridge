using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using Monitoring.Api.Tests.Infrastructure;

namespace Monitoring.Api.Tests.OpenApi;

/// <summary>
/// The context's published API contract (ADR-019 layer 6): the OpenAPI v1 document the build writes
/// (<c>artifacts/openapi/Monitoring.json</c>) is committed unchanged as <c>contracts/openapi/monitoring.v1.json</c>, which
/// the SPA generates its client from. A change to the API fails here until the snapshot is refreshed, locally:
/// <code>CAREBRIDGE_EXPORT_OPENAPI=true dotnet test tests/Monitoring.Api.Tests --filter "FullyQualifiedName~OpenApiSnapshotTests"</code>
/// On a build server (<c>CI=true</c>) the switch is ignored, so CI only ever compares.
/// </summary>
[Collection(MonitoringApiTestGroup.Name)]
public sealed class OpenApiSnapshotTests(MonitoringApiFactory factory)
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

        File.Exists(SnapshotPath).ShouldBeTrue($"contracts/openapi/monitoring.v1.json is missing. Export it with {ExportVariable}=true.");
        var snapshot = await File.ReadAllTextAsync(SnapshotPath, CancellationToken);

        // The snapshot is the document with a final newline (.editorconfig); nothing else may differ.
        snapshot.TrimEnd('\n').ShouldBe(
            buildTime.TrimEnd('\n'),
            $"contracts/openapi/monitoring.v1.json no longer matches the API. Refresh it locally with '{ExportVariable}=true "
            + "dotnet test tests/Monitoring.Api.Tests', commit it, and regenerate the SPA client if it uses this context.");
    }

    [Fact]
    public void ExportMode_IsNotUsedOnBuildServers() =>
        (ExportRequested && IsBuildServer).ShouldBeFalse($"{ExportVariable} is a local step. CI must only compare the snapshot, never write it.");

    [Fact]
    public void BuildTimeDocument_IsOpenApi31WithTheObservationAndAlertOperations()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(BuildTimePath));
        var root = document.RootElement;

        root.GetProperty("openapi").GetString().ShouldStartWith("3.1.");
        root.GetProperty("info").GetProperty("title").GetString().ShouldBe("Monitoring");
        var operations = root.GetProperty("paths").EnumerateObject()
            .SelectMany(path => path.Value.EnumerateObject().Select(operation =>
                $"{operation.Name.ToUpperInvariant()} {path.Name} {operation.Value.GetProperty("operationId").GetString()}"))
            .ToList();
        operations.ShouldBe(
            [
                "POST /api/v1/observations RecordObservation",
                "GET /api/v1/observations/{id} GetObservation",
                "POST /api/v1/observations:batch RecordObservationBatch",
                "GET /api/v1/cases/{caseId}/observations ListCaseObservations",
                "GET /api/v1/observation-types ListObservationTypes",
                "GET /api/v1/alerts ListAlerts",
                "GET /api/v1/alerts/{id} GetAlert",
                "POST /api/v1/alerts/{id}:acknowledge AcknowledgeAlert",
                "POST /api/v1/alerts/{id}:resolve ResolveAlert",
                "POST /api/v1/alerts:batchAcknowledge BatchAcknowledgeAlerts",
                "GET /api/v1/alerts:summarize SummarizeAlerts",
            ],
            ignoreOrder: true);
    }

    [Theory]
    [InlineData("/api/v1/observations")]
    [InlineData("/api/v1/observations:batch")]
    public void BuildTimeDocument_DocumentsTheRequiredIdempotencyKeyAndExamples(string path)
    {
        var record = JsonNode.Parse(File.ReadAllText(BuildTimePath))!["paths"]![path]!["post"]!;

        record["tags"]!.AsArray().Select(tag => (string?)tag).ShouldBe(["Observations"]);
        record["parameters"]!.AsArray().ShouldContain(parameter =>
            (string?)parameter!["name"] == "Idempotency-Key" && (string?)parameter["in"] == "header" && (bool?)parameter["required"] == true);
        record["requestBody"]!["content"]!["application/json"]!["example"].ShouldNotBeNull();
        var success = record["responses"]!.AsObject().Single(response => response.Key.StartsWith('2')).Value!;
        success["content"]!["application/json"]!["example"].ShouldNotBeNull();
        record["responses"]!["400"]!["content"]!["application/problem+json"]!["example"]!["errors"].ShouldNotBeNull();
    }

    [Fact]
    public void BuildTimeDocument_DocumentsTheSourceAsCamelCaseNames()
    {
        var root = JsonNode.Parse(File.ReadAllText(BuildTimePath))!;

        root.ToJsonString().ShouldContain("\"manual\"");
        root.ToJsonString().ShouldContain("\"device\"");
        root["paths"]!["/api/v1/cases/{caseId}/observations"]!["get"]!["responses"]!["200"]!["content"]!["application/json"]!
            ["example"]!["items"]![0]!["source"]!.GetValue<string>().ShouldBe("manual");
    }

    [Theory]
    [InlineData("/api/v1/alerts/{id}:acknowledge")]
    [InlineData("/api/v1/alerts/{id}:resolve")]
    public void BuildTimeDocument_AlertCommandsRequireIfMatch_AndDocumentEveryProblem(string path)
    {
        var command = JsonNode.Parse(File.ReadAllText(BuildTimePath))!["paths"]![path]!["post"]!;

        command["tags"]!.AsArray().Select(tag => (string?)tag).ShouldBe(["Alerts"]);
        command["parameters"]!.AsArray().ShouldContain(parameter =>
            (string?)parameter!["name"] == "If-Match" && (string?)parameter["in"] == "header" && (bool?)parameter["required"] == true);
        foreach (var status in new[] { "404", "409", "412", "428" })
        {
            command["responses"]![status]!["content"]!["application/problem+json"]!["example"].ShouldNotBeNull(status);
        }

        command["responses"]!["200"]!["content"]!["application/json"]!["example"]!["etag"].ShouldNotBeNull();
    }

    [Fact]
    public void BuildTimeDocument_GetAlert_DocumentsTheETagHeader() =>
        JsonNode.Parse(File.ReadAllText(BuildTimePath))!["paths"]!["/api/v1/alerts/{id}"]!["get"]!["responses"]!["200"]!["headers"]!["ETag"]
            .ShouldNotBeNull();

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
