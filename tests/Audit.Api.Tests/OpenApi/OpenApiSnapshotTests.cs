using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Audit.Api.Tests.Infrastructure;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;

namespace Audit.Api.Tests.OpenApi;

/// <summary>
/// The context's published API contract (ADR-019 layer 6): the OpenAPI v1 document the build writes
/// (<c>artifacts/openapi/Audit.json</c>) is committed unchanged as <c>contracts/openapi/audit.v1.json</c>, which the SPA's
/// audit screens will generate their client from (#85). A change to the API fails here until the snapshot is refreshed, locally:
/// <code>CAREBRIDGE_EXPORT_OPENAPI=true dotnet test tests/Audit.Api.Tests --filter "FullyQualifiedName~OpenApiSnapshotTests"</code>
/// On a build server (<c>CI=true</c>) the switch is ignored, so CI only ever compares.
/// </summary>
[Collection(AuditApiTestGroup.Name)]
public sealed class OpenApiSnapshotTests(AuditApiFactory factory)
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

        File.Exists(SnapshotPath).ShouldBeTrue($"contracts/openapi/audit.v1.json is missing. Export it with {ExportVariable}=true.");
        var snapshot = await File.ReadAllTextAsync(SnapshotPath, CancellationToken);

        // The snapshot is the document with a final newline (.editorconfig); nothing else may differ.
        snapshot.TrimEnd('\n').ShouldBe(
            buildTime.TrimEnd('\n'),
            $"contracts/openapi/audit.v1.json no longer matches the API. Refresh it locally with '{ExportVariable}=true "
            + "dotnet test tests/Audit.Api.Tests', commit it, and regenerate the SPA client if it uses this context.");
    }

    [Fact]
    public void ExportMode_IsNotUsedOnBuildServers() =>
        (ExportRequested && IsBuildServer).ShouldBeFalse($"{ExportVariable} is a local step. CI must only compare the snapshot, never write it.");

    [Fact]
    public void BuildTimeDocument_IsOpenApi31WithTheAuditOperations()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(BuildTimePath));
        var root = document.RootElement;

        root.GetProperty("openapi").GetString().ShouldStartWith("3.1.");
        root.GetProperty("info").GetProperty("title").GetString().ShouldBe("Audit");
        var operations = root.GetProperty("paths").EnumerateObject()
            .SelectMany(path => path.Value.EnumerateObject().Select(operation =>
                $"{operation.Name.ToUpperInvariant()} {path.Name} {operation.Value.GetProperty("operationId").GetString()}"))
            .ToList();
        operations.ShouldBe(
            [
                "GET /api/v1/audit-records ListAuditRecords",
                "GET /api/v1/audit-records/{id} GetAuditRecord",
                "GET /api/v1/audit-records:verify VerifyAuditChain",
                "GET /api/v1/audit-records:export ExportAuditRecords",
            ],
            ignoreOrder: true);
    }

    [Theory]
    [InlineData("/api/v1/audit-records", "application/json")]
    [InlineData("/api/v1/audit-records/{id}", "application/json")]
    [InlineData("/api/v1/audit-records:verify", "application/json")]
    [InlineData("/api/v1/audit-records:export", "text/csv")]
    public void BuildTimeDocument_EveryOperation_HasItsTagAndASuccessExample(string path, string mediaType)
    {
        var operation = JsonNode.Parse(File.ReadAllText(BuildTimePath))!["paths"]![path]!["get"]!;

        operation["tags"]!.AsArray().Select(tag => (string?)tag).ShouldBe(["AuditRecords"]);
        operation["responses"]!["200"]!["content"]![mediaType]!["example"].ShouldNotBeNull();
    }

    [Fact]
    public void BuildTimeDocument_GetAuditRecord_DocumentsTheNotFoundProblem() =>
        JsonNode.Parse(File.ReadAllText(BuildTimePath))!["paths"]!["/api/v1/audit-records/{id}"]!["get"]!["responses"]!["404"]!["content"]!["application/problem+json"]!["example"]
            .ShouldNotBeNull();

    [Fact]
    public void BuildTimeDocument_DocumentsTheChainStatusAndBreaksAsCamelCaseNames()
    {
        var document = File.ReadAllText(BuildTimePath);
        var example = JsonNode.Parse(document)!["paths"]!["/api/v1/audit-records:verify"]!["get"]!["responses"]!["200"]!["content"]!["application/json"]!["example"]!;

        example["status"]!.GetValue<string>().ShouldBe("intact");
        document.ShouldContain("\"broken\"");
        document.ShouldContain("\"previousHashMismatch\"");
    }

    [IntegrationFact]
    public async Task BuildTimeDocument_MatchesTheRuntimeDocument()
    {
        using var client = factory.CreateClient(Personas.Ava);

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
