using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using Coordination.Api.Tests.Infrastructure;

namespace Coordination.Api.Tests.OpenApi;

/// <summary>
/// The context's published API contract (ADR-019 layer 6): the OpenAPI v1 document the build writes
/// (<c>artifacts/openapi/Coordination.json</c>) is committed unchanged as <c>contracts/openapi/coordination.v1.json</c>, which
/// the SPA generates its client from. A change to the API fails here until the snapshot is refreshed, locally:
/// <code>CAREBRIDGE_EXPORT_OPENAPI=true dotnet test tests/Coordination.Api.Tests --filter "FullyQualifiedName~OpenApiSnapshotTests"</code>
/// On a build server (<c>CI=true</c>) the switch is ignored, so CI only ever compares.
/// </summary>
[Collection(CoordinationApiTestGroup.Name)]
public sealed class OpenApiSnapshotTests(CoordinationApiFactory factory)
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

        File.Exists(SnapshotPath).ShouldBeTrue($"contracts/openapi/coordination.v1.json is missing. Export it with {ExportVariable}=true.");
        var snapshot = await File.ReadAllTextAsync(SnapshotPath, CancellationToken);

        // The snapshot is the document with a final newline (.editorconfig); nothing else may differ.
        snapshot.TrimEnd('\n').ShouldBe(
            buildTime.TrimEnd('\n'),
            $"contracts/openapi/coordination.v1.json no longer matches the API. Refresh it locally with '{ExportVariable}=true "
            + "dotnet test tests/Coordination.Api.Tests', commit it, and regenerate the SPA client if it uses this context.");
    }

    [Fact]
    public void ExportMode_IsNotUsedOnBuildServers() =>
        (ExportRequested && IsBuildServer).ShouldBeFalse($"{ExportVariable} is a local step. CI must only compare the snapshot, never write it.");

    [Fact]
    public void BuildTimeDocument_IsOpenApi31WithTheTaskAndAppointmentOperations()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(BuildTimePath));
        var root = document.RootElement;

        root.GetProperty("openapi").GetString().ShouldStartWith("3.1.");
        root.GetProperty("info").GetProperty("title").GetString().ShouldBe("Coordination");
        var operations = root.GetProperty("paths").EnumerateObject()
            .SelectMany(path => path.Value.EnumerateObject().Select(operation =>
                $"{operation.Name.ToUpperInvariant()} {path.Name} {operation.Value.GetProperty("operationId").GetString()}"))
            .ToList();
        operations.ShouldBe(
            [
                "GET /api/v1/tasks ListTasks",
                "POST /api/v1/tasks CreateTask",
                "GET /api/v1/tasks/{id} GetTask",
                "POST /api/v1/tasks/{id}:start StartTask",
                "POST /api/v1/tasks/{id}:complete CompleteTask",
                "POST /api/v1/tasks/{id}:defer DeferTask",
                "POST /api/v1/tasks/{id}:reopen ReopenTask",
                "POST /api/v1/tasks/{id}:cancel CancelTask",
                "POST /api/v1/tasks/{id}:assign AssignTask",
                "GET /api/v1/tasks:summarize SummarizeTasks",
                "GET /api/v1/appointments ListAppointments",
                "POST /api/v1/appointments CreateAppointment",
                "GET /api/v1/appointments/{id} GetAppointment",
                "POST /api/v1/appointments/{id}:book BookAppointment",
                "POST /api/v1/appointments/{id}:complete CompleteAppointment",
                "POST /api/v1/appointments/{id}:cancel CancelAppointment",
                "POST /api/v1/appointments/{id}:markNoShow MarkNoShowAppointment",
            ],
            ignoreOrder: true);
    }

    [Fact]
    public void BuildTimeDocument_CreateTask_DocumentsTheRequiredIdempotencyKeyAndExamples()
    {
        var create = JsonNode.Parse(File.ReadAllText(BuildTimePath))!["paths"]!["/api/v1/tasks"]!["post"]!;

        create["tags"]!.AsArray().Select(tag => (string?)tag).ShouldBe(["Tasks"]);
        create["parameters"]!.AsArray().ShouldContain(parameter =>
            (string?)parameter!["name"] == "Idempotency-Key" && (string?)parameter["in"] == "header" && (bool?)parameter["required"] == true);
        create["requestBody"]!["content"]!["application/json"]!["example"].ShouldNotBeNull();
        create["responses"]!["201"]!["content"]!["application/json"]!["example"]!["etag"].ShouldNotBeNull();
        create["responses"]!["400"]!["content"]!["application/problem+json"]!["example"]!["errors"].ShouldNotBeNull();
    }

    [Fact]
    public void BuildTimeDocument_DocumentsEnumsAsCamelCaseNames()
    {
        var json = File.ReadAllText(BuildTimePath);

        json.ShouldContain("\"inProgress\"");
        json.ShouldContain("\"alertFollowUp\"");
        JsonNode.Parse(json)!["paths"]!["/api/v1/tasks/{id}"]!["get"]!["responses"]!["200"]!["content"]!["application/json"]!
            ["example"]!["status"]!.GetValue<string>().ShouldBe("open");
    }

    [Theory]
    [InlineData("/api/v1/tasks/{id}:start")]
    [InlineData("/api/v1/tasks/{id}:complete")]
    [InlineData("/api/v1/tasks/{id}:defer")]
    [InlineData("/api/v1/tasks/{id}:reopen")]
    [InlineData("/api/v1/tasks/{id}:cancel")]
    [InlineData("/api/v1/tasks/{id}:assign")]
    public void BuildTimeDocument_TaskCommandsRequireIfMatch_AndDocumentEveryProblem(string path)
    {
        var command = JsonNode.Parse(File.ReadAllText(BuildTimePath))!["paths"]![path]!["post"]!;

        command["tags"]!.AsArray().Select(tag => (string?)tag).ShouldBe(["Tasks"]);
        command["parameters"]!.AsArray().ShouldContain(parameter =>
            (string?)parameter!["name"] == "If-Match" && (string?)parameter["in"] == "header" && (bool?)parameter["required"] == true);
        foreach (var status in new[] { "404", "409", "412", "428" })
        {
            command["responses"]![status]!["content"]!["application/problem+json"]!["example"].ShouldNotBeNull(status);
        }

        command["responses"]!["200"]!["content"]!["application/json"]!["example"]!["etag"].ShouldNotBeNull();
    }

    [Theory]
    [InlineData("/api/v1/tasks/{id}:start")]
    [InlineData("/api/v1/tasks/{id}:complete")]
    public void BuildTimeDocument_CommandsWithATaskRule_DocumentThe403(string path) =>
        JsonNode.Parse(File.ReadAllText(BuildTimePath))!["paths"]![path]!["post"]!["responses"]!["403"]!["content"]!["application/problem+json"]!
            ["example"]!["rule"].ShouldNotBeNull();

    [Theory]
    [InlineData("/api/v1/appointments/{id}:book")]
    [InlineData("/api/v1/appointments/{id}:complete")]
    [InlineData("/api/v1/appointments/{id}:cancel")]
    [InlineData("/api/v1/appointments/{id}:markNoShow")]
    public void BuildTimeDocument_AppointmentCommandsRequireIfMatch_AndDocumentEveryProblem(string path)
    {
        var command = JsonNode.Parse(File.ReadAllText(BuildTimePath))!["paths"]![path]!["post"]!;

        command["tags"]!.AsArray().Select(tag => (string?)tag).ShouldBe(["Appointments"]);
        command["parameters"]!.AsArray().ShouldContain(parameter =>
            (string?)parameter!["name"] == "If-Match" && (string?)parameter["in"] == "header" && (bool?)parameter["required"] == true);
        foreach (var status in new[] { "404", "409", "412", "428" })
        {
            command["responses"]![status]!["content"]!["application/problem+json"]!["example"].ShouldNotBeNull(status);
        }

        command["responses"]!["200"]!["content"]!["application/json"]!["example"]!["etag"].ShouldNotBeNull();
    }

    [Fact]
    public void BuildTimeDocument_CreateAppointment_DocumentsTheRequiredIdempotencyKeyAndExamples()
    {
        var create = JsonNode.Parse(File.ReadAllText(BuildTimePath))!["paths"]!["/api/v1/appointments"]!["post"]!;

        create["tags"]!.AsArray().Select(tag => (string?)tag).ShouldBe(["Appointments"]);
        create["parameters"]!.AsArray().ShouldContain(parameter =>
            (string?)parameter!["name"] == "Idempotency-Key" && (string?)parameter["in"] == "header" && (bool?)parameter["required"] == true);
        create["requestBody"]!["content"]!["application/json"]!["example"].ShouldNotBeNull();
        create["responses"]!["201"]!["content"]!["application/json"]!["example"]!["status"]!.GetValue<string>().ShouldBe("proposed");
        create["responses"]!["400"]!["content"]!["application/problem+json"]!["example"]!["errors"].ShouldNotBeNull();
    }

    [Fact]
    public void BuildTimeDocument_GetAppointment_DocumentsTheETagHeader() =>
        JsonNode.Parse(File.ReadAllText(BuildTimePath))!["paths"]!["/api/v1/appointments/{id}"]!["get"]!["responses"]!["200"]!["headers"]!["ETag"]
            .ShouldNotBeNull();

    [Fact]
    public void BuildTimeDocument_GetTask_DocumentsTheETagHeader() =>
        JsonNode.Parse(File.ReadAllText(BuildTimePath))!["paths"]!["/api/v1/tasks/{id}"]!["get"]!["responses"]!["200"]!["headers"]!["ETag"]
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
