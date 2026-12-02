using BuildingBlocks.Security.Tests.Infrastructure;
using CareBridge.BuildingBlocks.Security;
using CareBridge.BuildingBlocks.Testing.Auth;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;

namespace BuildingBlocks.Security.Tests;

/// <summary>
/// The authorization-matrix kit that every context's tests use (CareBridge.BuildingBlocks.Testing.Auth): the matrix
/// theory passes on a service that follows its matrix, and the completeness check catches every way a service can break
/// it. A kit that cannot fail would prove nothing.
/// </summary>
public sealed class AuthorizationMatrixKitTests
{
    private static readonly EndpointAuthorizationMatrix CaseMatrix = new()
    {
        { "POST", "/api/v1/cases", Permissions.Cases.Write },
        { "GET", "/api/v1/cases/{id:guid}", Permissions.Cases.Read },
        { "GET", "/api/v1/audit/entries", Permissions.Audit.Read },
        { "GET", "/api/v1/me", Permissions.Notifications.Inbox },
    };

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    public static TheoryData<string, string, string> PersonaCases => CaseMatrix.PersonaCases();

    [Fact]
    public async Task Audit_ServiceThatFollowsItsMatrix_HasNoProblems()
    {
        await using var app = await SecuredTestApp.StartAsync(SecuredTestApp.MapCaseEndpoints);

        var problems = await EndpointAuthorizationAudit.FindProblemsAsync(app.Services, CaseMatrix);

        problems.ShouldBeEmpty();
    }

    [Fact]
    public async Task Discover_ListsRoutesMethodsAndPermissions()
    {
        await using var app = await SecuredTestApp.StartAsync(SecuredTestApp.MapCaseEndpoints);

        var endpoints = EndpointAuthorizationAudit.Discover(app.Services);

        endpoints.ShouldContain(endpoint => endpoint.Method == "POST" && endpoint.Route == "/api/v1/cases" && endpoint.Permissions.Single() == Permissions.Cases.Write);
        endpoints.ShouldContain(endpoint => endpoint.Route == "/health/live" && endpoint.AllowsAnonymous && endpoint.Method == "*");
    }

    [Theory]
    [MemberData(nameof(PersonaCases))]
    public async Task MatrixClient_ServiceThatFollowsItsMatrix_Passes(string method, string route, string persona)
    {
        await using var app = await SecuredTestApp.StartAsync(SecuredTestApp.MapCaseEndpoints);
        using var client = app.CreateMatrixClient();

        await client.AssertPersonaAsync(CaseMatrix.Get(method, route), Personas.ByKey(persona), CancellationToken);
    }

    [Fact]
    public async Task MatrixClient_EndpointThatRequiresTheWrongPermission_Fails()
    {
        // The service requires audit.read where the matrix says cases.read: Dr. Lee must get through but gets 403.
        await using var app = await SecuredTestApp.StartAsync(endpoints =>
            endpoints.MapGet("/api/v1/cases/{id:guid}", (Guid id) => Results.Ok()).RequirePermission(Permissions.Audit.Read));
        using var client = app.CreateMatrixClient();

        var failure = await Should.ThrowAsync<AuthorizationMatrixException>(() =>
            client.AssertPersonaAsync(CaseMatrix.Get("GET", "/api/v1/cases/{id:guid}"), Personas.DrLee, CancellationToken));

        failure.Message.ShouldContain("must be let through, but got 403");
    }

    [Fact]
    public async Task MatrixClient_AnonymousEndpoint_FailsTheChallengeCheck()
    {
        await using var app = await SecuredTestApp.StartAsync(endpoints =>
            endpoints.MapGet("/api/v1/cases/{id:guid}", (Guid id) => Results.Ok()).AllowAnonymous());
        using var client = app.CreateMatrixClient();

        await Should.ThrowAsync<AuthorizationMatrixException>(() =>
            client.AssertAnonymousIsChallengedAsync(CaseMatrix.Get("GET", "/api/v1/cases/{id:guid}"), CancellationToken));
    }

    [Fact]
    public async Task Audit_EndpointWithoutPermission_IsReported()
    {
        var problems = await ProblemsOfAsync(endpoints => endpoints.MapGet("/api/v1/cases/{id:guid}/notes", () => Results.Ok()));

        problems.ShouldContain(problem => problem.Contains("GET /api/v1/cases/{id:guid}/notes declares no permission", StringComparison.Ordinal));
        problems.ShouldContain(problem => problem.Contains("GET /api/v1/cases/{id:guid}/notes has no entry in the authorization matrix", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Audit_AnonymousEndpointOutsideTheAllowList_IsReported()
    {
        var problems = await ProblemsOfAsync(endpoints => endpoints.MapGet("/api/v1/public", () => Results.Ok()).AllowAnonymous());

        problems.ShouldContain(problem => problem.Contains("GET /api/v1/public allows anonymous access", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Audit_PermissionOnGroupAndEndpoint_IsReported()
    {
        var problems = await ProblemsOfAsync(endpoints => endpoints.MapGroup("/api/v1/tasks")
            .RequirePermission(Permissions.Coordination.Read)
            .MapGet("/", () => Results.Ok())
            .RequirePermission(Permissions.Coordination.Write));

        problems.ShouldContain(problem => problem.Contains("GET /api/v1/tasks declares 2 permissions", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Audit_RequireAuthorizationWithoutAPermission_IsReported()
    {
        var problems = await ProblemsOfAsync(endpoints => endpoints.MapGet("/api/v1/tasks", () => Results.Ok()).RequireAuthorization());

        problems.ShouldContain(problem => problem.Contains("GET /api/v1/tasks uses authorization data", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Audit_PermissionThatDiffersFromTheMatrix_IsReported()
    {
        await using var app = await SecuredTestApp.StartAsync(endpoints =>
            endpoints.MapPost("/api/v1/cases", () => Results.Ok()).RequirePermission(Permissions.Cases.Read));
        var matrix = new EndpointAuthorizationMatrix { { "POST", "/api/v1/cases", Permissions.Cases.Write } };

        var problems = await EndpointAuthorizationAudit.FindProblemsAsync(app.Services, matrix);

        problems.ShouldBe(["POST /api/v1/cases requires cases.read, but the authorization matrix says cases.write."]);
    }

    [Fact]
    public async Task Audit_MatrixEntryWithoutEndpoint_IsReported()
    {
        await using var app = await SecuredTestApp.StartAsync(_ => { });
        var matrix = new EndpointAuthorizationMatrix { { "DELETE", "/api/v1/cases/{id:guid}", Permissions.Cases.Write } };

        var problems = await EndpointAuthorizationAudit.FindProblemsAsync(app.Services, matrix);

        problems.ShouldBe(["The matrix has DELETE /api/v1/cases/{id:guid}, but the service maps no such endpoint. Remove or update the entry."]);
    }

    [Fact]
    public async Task AssertComplete_WithProblems_ThrowsListingThemAll()
    {
        await using var app = await SecuredTestApp.StartAsync(endpoints =>
        {
            endpoints.MapGet("/api/v1/a", () => Results.Ok());
            endpoints.MapGet("/api/v1/b", () => Results.Ok()).AllowAnonymous();
        });

        var failure = await Should.ThrowAsync<AuthorizationMatrixException>(() =>
            EndpointAuthorizationAudit.AssertCompleteAsync(app.Services, new EndpointAuthorizationMatrix()));

        failure.Message.ShouldContain("3 problem(s)");
    }

    [Fact]
    public void Matrix_UnknownPermissionOrDuplicate_IsRejected()
    {
        Should.Throw<ArgumentException>(() => new EndpointAuthorizationMatrix { { "GET", "/x", "cases.delete" } });
        Should.Throw<ArgumentException>(() => new EndpointAuthorizationMatrix
        {
            { "GET", "/x/", Permissions.Cases.Read },
            { "get", "/x", Permissions.Cases.Read },
        });
    }

    [Fact]
    public async Task RequirePermission_UnknownPermission_Throws()
    {
        await using var app = WebApplication.CreateSlimBuilder().Build();

        Should.Throw<ArgumentException>(() => app.MapGet("/x", () => "x").RequirePermission("cases.delete"));
    }

    [Theory]
    [InlineData("/api/v1/cases/{id:guid}/notes/{noteId:int}", "/api/v1/cases/*/notes/1")]
    [InlineData("/api/v1/tasks/{slug}", "/api/v1/tasks/sample")]
    [InlineData("api/v1/tasks/", "/api/v1/tasks")]
    public void SamplePath_FillsParametersAccordingToTheirConstraints(string route, string expected)
    {
        var path = RouteTemplates.SamplePath(route);

        path.ShouldMatch("^" + System.Text.RegularExpressions.Regex.Escape(expected).Replace("\\*", "[0-9a-f-]{36}", StringComparison.Ordinal) + "$");
    }

    [Fact]
    public void AnonymousAllowList_IsWhatServiceDefaultsMaps()
    {
        EndpointAuthorizationAudit.AnonymousAllowList.ShouldBe(
            [ServiceDefaultsExtensions.LivenessEndpointPath, ServiceDefaultsExtensions.ReadinessEndpointPath],
            ignoreOrder: true);
    }

    private static async Task<IReadOnlyList<string>> ProblemsOfAsync(Action<Microsoft.AspNetCore.Routing.IEndpointRouteBuilder> map)
    {
        await using var app = await SecuredTestApp.StartAsync(map);
        return await EndpointAuthorizationAudit.FindProblemsAsync(app.Services, new EndpointAuthorizationMatrix());
    }
}
