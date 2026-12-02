using System.ComponentModel.DataAnnotations;
using System.Diagnostics;
using System.Net;
using System.Text.Json;
using CareBridge.Shared.Infrastructure.Extensions;
using CareBridge.Shared.Infrastructure.Middleware;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BuildingBlocks.Observability.Tests.Legacy;

/// <summary>
/// The legacy error handler (#169): an exception that escapes an endpoint becomes an RFC 9457 problem with a fixed
/// detail and a <c>traceId</c>, in every environment, and the exception goes to the logs only. Runs the real
/// <c>AddCareBridgeDefaults</c> / <c>UseCareBridgeDefaults</c> pipeline on a <see cref="TestServer"/>.
/// </summary>
public sealed class ExceptionHandlerMiddlewareTests
{
    // Stands in for request data an exception message can echo, such as a SqlClient parameter value. Synthetic.
    private const string Sentinel = "SENTINEL-Synthetic-Testpatient-1970-01-01";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    public static TheoryData<string> HostEnvironments() => [Environments.Development, Environments.Production];

    [Theory]
    [MemberData(nameof(HostEnvironments))]
    public async Task UnhandledException_Returns500ProblemWithTraceId_AndNoExceptionText(string environment)
    {
        await using var app = await TestApp.StartAsync(environment);

        using var response = await app.Client.GetAsync(new Uri("/throw/unhandled", UriKind.Relative), CancellationToken);
        var body = await response.Content.ReadAsStringAsync(CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        body.ShouldNotContain(Sentinel);
        body.ShouldNotContain(nameof(SyntheticFailureException));
        body.ShouldNotContain("   at ");

        using var problem = JsonDocument.Parse(body);
        var root = problem.RootElement;
        root.GetProperty("status").GetInt32().ShouldBe(500);
        root.GetProperty("title").GetString().ShouldBe("Internal Server Error");
        root.GetProperty("detail").GetString().ShouldBe("An error occurred processing your request.");
        root.GetProperty("instance").GetString().ShouldBe("/throw/unhandled");
        root.GetProperty("traceId").GetString().ShouldNotBeNullOrWhiteSpace();
        root.GetProperty("correlationId").GetString().ShouldNotBeNullOrWhiteSpace();
        root.TryGetProperty("exception", out _).ShouldBeFalse();
    }

    [Theory]
    [MemberData(nameof(HostEnvironments))]
    public async Task TraceId_IsTheCallersW3CTraceId(string environment)
    {
        await using var app = await TestApp.StartAsync(environment);
        var traceId = ActivityTraceId.CreateRandom();
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/throw/unhandled", UriKind.Relative));
        request.Headers.Add("traceparent", $"00-{traceId}-{ActivitySpanId.CreateRandom()}-01");

        using var response = await app.Client.SendAsync(request, CancellationToken);

        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(CancellationToken));
        problem.RootElement.GetProperty("traceId").GetString().ShouldBe(traceId.ToHexString());
    }

    [Theory]
    [MemberData(nameof(HostEnvironments))]
    public async Task UnhandledException_IsLoggedWithItsMessage_ThroughTheSourceGeneratedLogger(string environment)
    {
        await using var app = await TestApp.StartAsync(environment);

        using var response = await app.Client.GetAsync(new Uri("/throw/unhandled", UriKind.Relative), CancellationToken);

        // The logs keep the exception (with its stack trace) for the developer; the response does not.
        var log = app.Logs.Records.Where(record => record.EventName == "LogUnhandledException").ShouldHaveSingleItem();
        log.Category.ShouldBe(typeof(ExceptionHandlerMiddleware).FullName);
        log.Level.ShouldBe(LogLevel.Error);
        log.Exception.ShouldBeOfType<SyntheticFailureException>().Message.ShouldContain(Sentinel);
        log.State["StatusCode"].ShouldBe(500);
        log.Message.ShouldNotContain(Sentinel);
    }

    [Theory]
    [InlineData("validation", HttpStatusCode.BadRequest, "Validation Error", "The request is not valid.")]
    [InlineData("not-found", HttpStatusCode.NotFound, "Not Found", "The requested resource was not found.")]
    [InlineData("conflict", HttpStatusCode.Conflict, "Conflict", "The request conflicts with the current state of the resource.")]
    public async Task KnownExceptions_KeepTheirStatus_WithAFixedDetail(string kind, HttpStatusCode status, string title, string detail)
    {
        foreach (var environment in new[] { Environments.Development, Environments.Production })
        {
            await using var app = await TestApp.StartAsync(environment);

            using var response = await app.Client.GetAsync(new Uri($"/throw/{kind}", UriKind.Relative), CancellationToken);
            var body = await response.Content.ReadAsStringAsync(CancellationToken);

            response.StatusCode.ShouldBe(status);
            body.ShouldNotContain(Sentinel);
            using var problem = JsonDocument.Parse(body);
            problem.RootElement.GetProperty("title").GetString().ShouldBe(title);
            problem.RootElement.GetProperty("detail").GetString().ShouldBe(detail);
            problem.RootElement.GetProperty("traceId").GetString().ShouldNotBeNullOrWhiteSpace();
        }
    }

    [Fact]
    public void CreateProblem_NeverUsesTheExceptionMessage()
    {
        Exception[] exceptions =
        [
            new SyntheticFailureException(Sentinel),
            new ValidationException(Sentinel),
            new KeyNotFoundException(Sentinel),
            new InvalidOperationException(Sentinel),
        ];

        foreach (var exception in exceptions)
        {
            var problem = ExceptionHandlerMiddleware.CreateProblem(exception);
            problem.Detail.ShouldNotBeNullOrWhiteSpace();
            problem.Detail.ShouldNotContain(Sentinel);
            problem.Title.ShouldNotBeNull().ShouldNotContain(Sentinel);
        }
    }

    /// <summary>A legacy service pipeline with endpoints that throw, on an in-memory test server.</summary>
    private sealed class TestApp : IAsyncDisposable
    {
        private readonly WebApplication _app;

        private TestApp(WebApplication app, LogCollection logs)
        {
            _app = app;
            Logs = logs;
            Client = app.GetTestClient();
        }

        public HttpClient Client { get; }

        public LogCollection Logs { get; }

        public static async Task<TestApp> StartAsync(string environment)
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                EnvironmentName = environment,
                ApplicationName = typeof(ExceptionHandlerMiddlewareTests).Assembly.GetName().Name,
            });
            builder.WebHost.UseTestServer();
            var logs = new LogCollection();
            builder.Logging.AddProvider(logs);
            builder.AddCareBridgeDefaults();

            var app = builder.Build();
            app.UseCareBridgeDefaults();
            app.MapGet("/throw/unhandled", IResult () => throw new SyntheticFailureException(Sentinel));
            app.MapGet("/throw/validation", IResult () => throw new ValidationException(Sentinel));
            app.MapGet("/throw/not-found", IResult () => throw new KeyNotFoundException(Sentinel));
            app.MapGet("/throw/conflict", IResult () => throw new InvalidOperationException(Sentinel));

            await app.StartAsync(CancellationToken);
            return new TestApp(app, logs);
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _app.StopAsync(CancellationToken);
            await _app.DisposeAsync();
        }
    }

    private sealed class SyntheticFailureException(string message) : Exception(message);
}
