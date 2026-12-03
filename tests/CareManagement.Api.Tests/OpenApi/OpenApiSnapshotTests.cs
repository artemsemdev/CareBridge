using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareManagement.Api.Features.ListCases;
using CareManagement.Api.Tests.Infrastructure;

namespace CareManagement.Api.Tests.OpenApi;

/// <summary>
/// The context's published API contract (ADR-019 layer 6): the OpenAPI v1 document the build writes
/// (<c>artifacts/openapi/CareManagement.json</c>) is committed unchanged as
/// <c>contracts/openapi/care-management.v1.json</c>, which the SPA generates its client from. A change to the API fails
/// here until the snapshot is refreshed, locally:
/// <code>CAREBRIDGE_EXPORT_OPENAPI=true dotnet test tests/CareManagement.Api.Tests --filter "FullyQualifiedName~OpenApiSnapshotTests"</code>
/// On a build server (<c>CI=true</c>) the switch is ignored, so CI only ever compares.
/// </summary>
[Collection(CareManagementApiTestGroup.Name)]
public sealed class OpenApiSnapshotTests(CareManagementApiFactory factory)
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

        File.Exists(SnapshotPath).ShouldBeTrue($"contracts/openapi/care-management.v1.json is missing. Export it with {ExportVariable}=true.");
        var snapshot = await File.ReadAllTextAsync(SnapshotPath, CancellationToken);

        // The snapshot is the document with a final newline (.editorconfig); nothing else may differ.
        snapshot.TrimEnd('\n').ShouldBe(
            buildTime.TrimEnd('\n'),
            $"contracts/openapi/care-management.v1.json no longer matches the API. Refresh it locally with '{ExportVariable}=true "
            + "dotnet test tests/CareManagement.Api.Tests', commit it, and regenerate the SPA client if it uses this context.");
    }

    [Fact]
    public void ExportMode_IsNotUsedOnBuildServers() =>
        (ExportRequested && IsBuildServer).ShouldBeFalse($"{ExportVariable} is a local step. CI must only compare the snapshot, never write it.");

    [Fact]
    public void BuildTimeDocument_IsOpenApi31WithTheCaseOperations()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(BuildTimePath));
        var root = document.RootElement;

        root.GetProperty("openapi").GetString().ShouldStartWith("3.1.");
        root.GetProperty("info").GetProperty("title").GetString().ShouldBe("CareManagement");
        var operations = root.GetProperty("paths").EnumerateObject()
            .SelectMany(path => path.Value.EnumerateObject().Select(operation =>
                $"{operation.Name.ToUpperInvariant()} {path.Name} {operation.Value.GetProperty("operationId").GetString()}"))
            .ToList();
        operations.ShouldBe(
            [
                "POST /api/v1/cases OpenCase",
                "GET /api/v1/cases ListCases",
                "GET /api/v1/cases/{id} GetCase",
                "POST /api/v1/cases/{id}:transition TransitionCase",
                "GET /api/v1/cases/{id}/care-plan GetCarePlan",
                "POST /api/v1/cases/{id}/care-plan/milestones/{milestoneId}:complete CompleteMilestone",
                "POST /api/v1/cases/{id}/care-plan/milestones/{milestoneId}:skip SkipMilestone",
            ],
            ignoreOrder: true);
    }

    [Fact]
    public void BuildTimeDocument_DocumentsTheConditionalRequestHeadersAndExamples()
    {
        var paths = JsonNode.Parse(File.ReadAllText(BuildTimePath))!["paths"]!;
        var transition = paths["/api/v1/cases/{id}:transition"]!["post"]!;
        var open = paths["/api/v1/cases"]!["post"]!;

        transition["parameters"]!.AsArray().ShouldContain(parameter =>
            (string?)parameter!["name"] == "If-Match" && (string?)parameter["in"] == "header" && (bool?)parameter["required"] == true);
        transition["responses"]!.AsObject().Select(response => response.Key)
            .ShouldBe(["200", "400", "404", "409", "412", "428", "500"], ignoreOrder: true);
        transition["responses"]!["200"]!["headers"]!["ETag"].ShouldNotBeNull();
        open["responses"]!["201"]!["headers"]!["ETag"].ShouldNotBeNull();
        open["parameters"]!.AsArray().ShouldContain(parameter => (string?)parameter!["name"] == "Idempotency-Key");
        open["requestBody"]!["content"]!["application/json"]!["example"].ShouldNotBeNull();
        open["responses"]!["201"]!["content"]!["application/json"]!["example"]!["status"]!.GetValue<string>().ShouldBe("active");
    }

    [Fact]
    public void BuildTimeDocument_DocumentsTheCaseListSortAsAnEnumWithItsDefault()
    {
        var list = JsonNode.Parse(File.ReadAllText(BuildTimePath))!["paths"]!["/api/v1/cases"]!["get"]!;

        var sort = list["parameters"]!.AsArray().Single(parameter => (string?)parameter!["name"] == "sort")!;

        sort["in"]!.GetValue<string>().ShouldBe("query");
        ((bool?)sort["required"] ?? false).ShouldBeFalse();
        sort["schema"]!["type"]!.GetValue<string>().ShouldBe("string");
        sort["schema"]!["enum"]!.AsArray().Select(value => value!.GetValue<string>())
            .ShouldBe(CaseListSort.All.Select(value => value.Value));
        sort["schema"]!["default"]!.GetValue<string>().ShouldBe("-dischargeDate");
        sort["example"]!.GetValue<string>().ShouldBeOneOf([.. CaseListSort.All.Select(value => value.Value)]);
        sort["description"]!.GetValue<string>().ShouldContain("lifecycle");
        list["responses"]!["200"]!["content"]!["application/json"]!["example"]!["items"]![0]!["openedAt"].ShouldNotBeNull();
    }

    [Theory]
    [InlineData("/api/v1/cases/{id}/care-plan/milestones/{milestoneId}:complete")]
    [InlineData("/api/v1/cases/{id}/care-plan/milestones/{milestoneId}:skip")]
    public void BuildTimeDocument_DocumentsTheMilestoneCommands(string path)
    {
        var paths = JsonNode.Parse(File.ReadAllText(BuildTimePath))!["paths"]!;
        var command = paths[path]!["post"]!;

        command["tags"]!.AsArray().Select(tag => (string?)tag).ShouldBe(["CarePlans"]);
        command["parameters"]!.AsArray().ShouldContain(parameter =>
            (string?)parameter!["name"] == "If-Match" && (string?)parameter["in"] == "header" && (bool?)parameter["required"] == true);
        command["responses"]!.AsObject().Select(response => response.Key)
            .ShouldBe(["200", "400", "404", "409", "412", "428", "500"], ignoreOrder: true);
        command["responses"]!["200"]!["headers"]!["ETag"].ShouldNotBeNull();
        command["requestBody"]!["content"]!["application/json"]!["example"].ShouldNotBeNull();
        foreach (var status in new[] { "200", "400", "404", "409", "412", "428" })
        {
            var content = command["responses"]![status]!["content"]!.AsObject().Single().Value!;
            content["example"].ShouldNotBeNull($"{path} has an example for {status}");
        }

        var get = paths["/api/v1/cases/{id}/care-plan"]!["get"]!;
        get["responses"]!["200"]!["headers"]!["ETag"].ShouldNotBeNull();
        get["responses"]!["200"]!["content"]!["application/json"]!["example"]!["progress"]!["total"]!.GetValue<int>().ShouldBe(3);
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
