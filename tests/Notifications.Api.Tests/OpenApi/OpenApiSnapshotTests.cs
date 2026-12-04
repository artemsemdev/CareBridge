using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using Notifications.Api.Tests.Infrastructure;

namespace Notifications.Api.Tests.OpenApi;

/// <summary>
/// The context's published API contract (ADR-019 layer 6): the OpenAPI v1 document the build writes
/// (<c>artifacts/openapi/Notifications.json</c>) is committed unchanged as <c>contracts/openapi/notifications.v1.json</c>, which
/// the SPA's notification center will generate its client from (#82). A change to the API fails here until the snapshot is refreshed, locally:
/// <code>CAREBRIDGE_EXPORT_OPENAPI=true dotnet test tests/Notifications.Api.Tests --filter "FullyQualifiedName~OpenApiSnapshotTests"</code>
/// On a build server (<c>CI=true</c>) the switch is ignored, so CI only ever compares.
/// </summary>
[Collection(NotificationsApiTestGroup.Name)]
public sealed class OpenApiSnapshotTests(NotificationsApiFactory factory)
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

        File.Exists(SnapshotPath).ShouldBeTrue($"contracts/openapi/notifications.v1.json is missing. Export it with {ExportVariable}=true.");
        var snapshot = await File.ReadAllTextAsync(SnapshotPath, CancellationToken);

        // The snapshot is the document with a final newline (.editorconfig); nothing else may differ.
        snapshot.TrimEnd('\n').ShouldBe(
            buildTime.TrimEnd('\n'),
            $"contracts/openapi/notifications.v1.json no longer matches the API. Refresh it locally with '{ExportVariable}=true "
            + "dotnet test tests/Notifications.Api.Tests', commit it, and regenerate the SPA client if it uses this context.");
    }

    [Fact]
    public void ExportMode_IsNotUsedOnBuildServers() =>
        (ExportRequested && IsBuildServer).ShouldBeFalse($"{ExportVariable} is a local step. CI must only compare the snapshot, never write it.");

    [Fact]
    public void BuildTimeDocument_IsOpenApi31WithTheInboxOperations()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(BuildTimePath));
        var root = document.RootElement;

        root.GetProperty("openapi").GetString().ShouldStartWith("3.1.");
        root.GetProperty("info").GetProperty("title").GetString().ShouldBe("Notifications");
        var operations = root.GetProperty("paths").EnumerateObject()
            .SelectMany(path => path.Value.EnumerateObject().Select(operation =>
                $"{operation.Name.ToUpperInvariant()} {path.Name} {operation.Value.GetProperty("operationId").GetString()}"))
            .ToList();
        operations.ShouldBe(
            [
                "GET /api/v1/notifications ListNotifications",
                "GET /api/v1/notifications/{id} GetNotification",
                "POST /api/v1/notifications/{id}:markRead MarkNotificationRead",
                "GET /api/v1/notifications:countUnread CountUnreadNotifications",
                "POST /api/v1/notifications:markAllRead MarkAllNotificationsRead",
            ],
            ignoreOrder: true);
    }

    [Theory]
    [InlineData("/api/v1/notifications", "get")]
    [InlineData("/api/v1/notifications/{id}", "get")]
    [InlineData("/api/v1/notifications/{id}:markRead", "post")]
    [InlineData("/api/v1/notifications:countUnread", "get")]
    [InlineData("/api/v1/notifications:markAllRead", "post")]
    public void BuildTimeDocument_EveryOperation_HasItsTagAndASuccessExample(string path, string method)
    {
        var operation = JsonNode.Parse(File.ReadAllText(BuildTimePath))!["paths"]![path]![method]!;

        operation["tags"]!.AsArray().Select(tag => (string?)tag).ShouldBe(["Notifications"]);
        operation["responses"]!["200"]!["content"]!["application/json"]!["example"].ShouldNotBeNull();
    }

    [Theory]
    [InlineData("/api/v1/notifications/{id}", "get")]
    [InlineData("/api/v1/notifications/{id}:markRead", "post")]
    public void BuildTimeDocument_SingleNotificationOperations_DocumentTheNotFoundProblem(string path, string method) =>
        JsonNode.Parse(File.ReadAllText(BuildTimePath))!["paths"]![path]![method]!["responses"]!["404"]!["content"]!["application/problem+json"]!["example"]
            .ShouldNotBeNull();

    [Fact]
    public void BuildTimeDocument_DocumentsTheEnumsAsCamelCaseNames()
    {
        var example = JsonNode.Parse(File.ReadAllText(BuildTimePath))!["paths"]!["/api/v1/notifications/{id}"]!["get"]!["responses"]!["200"]!["content"]!["application/json"]!["example"]!;

        example["kind"]!.GetValue<string>().ShouldBe("alertRaised");
        example["severity"]!.GetValue<string>().ShouldBe("critical");
        File.ReadAllText(BuildTimePath).ShouldContain("\"alertEscalated\"");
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
