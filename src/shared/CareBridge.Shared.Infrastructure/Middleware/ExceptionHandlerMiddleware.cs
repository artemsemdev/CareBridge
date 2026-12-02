using System.ComponentModel.DataAnnotations;
using System.Diagnostics;
using System.Text.Json;
using CareBridge.Shared.Contracts.Serialization;
using CareBridge.Shared.Infrastructure.Correlation;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace CareBridge.Shared.Infrastructure.Middleware;

// Security (#169): exception messages are never returned to clients, in any environment. They can contain request
// data, for example parameter values echoed by EF Core or SqlClient, which here may be PHI. The response is an
// RFC 9457 ProblemDetails with a fixed title and detail per status, plus traceId and correlationId so that a developer
// can find the exception in the logs and the trace.
// Log Hygiene: the exception, with its stack trace, is logged through the source-generated logger.
public partial class ExceptionHandlerMiddleware
{
    /// <summary>The extension member that carries the W3C trace id, as in CareBridge.BuildingBlocks.Api.</summary>
    public const string TraceIdKey = "traceId";

    /// <summary>The extension member that carries the legacy correlation id.</summary>
    public const string CorrelationIdKey = "correlationId";

    private readonly RequestDelegate _next;
    private readonly ILogger<ExceptionHandlerMiddleware> _logger;

    public ExceptionHandlerMiddleware(RequestDelegate next, ILogger<ExceptionHandlerMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context, ICorrelationIdAccessor correlationAccessor)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(correlationAccessor);

        try
        {
            await _next(context);
        }
        catch (Exception ex)
        {
            var problem = CreateProblem(ex);
            LogUnhandledException(_logger, ex, problem.Status!.Value, correlationAccessor.CorrelationId);

            if (context.Response.HasStarted)
            {
                // Too late for a problem response; the server aborts the response.
                throw;
            }

            await WriteProblemAsync(context, problem, correlationAccessor.CorrelationId);
        }
    }

    /// <summary>
    /// Maps an exception to a problem with a fixed title and detail. The known exceptions keep their v0.6 status codes;
    /// none of the texts comes from the exception.
    /// </summary>
    /// <param name="exception">The exception that escaped the endpoint.</param>
    /// <returns>The problem, without the request-specific members.</returns>
    public static ProblemDetails CreateProblem(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        var (status, title, detail) = exception switch
        {
            ValidationException => (StatusCodes.Status400BadRequest, "Validation Error", "The request is not valid."),
            KeyNotFoundException => (StatusCodes.Status404NotFound, "Not Found", "The requested resource was not found."),
            InvalidOperationException => (StatusCodes.Status409Conflict, "Conflict", "The request conflicts with the current state of the resource."),
            _ when exception.GetType().Name == "DbUpdateException" => (StatusCodes.Status409Conflict, "Data Conflict", "The request conflicts with data that is already stored."),
            _ => (StatusCodes.Status500InternalServerError, "Internal Server Error", "An error occurred processing your request."),
        };

        return new ProblemDetails { Status = status, Title = title, Detail = detail };
    }

    /// <summary>
    /// Returns the 32-hex-digit W3C trace id of the current request, the id the Aspire dashboard and Azure Monitor search
    /// by, or <see cref="HttpContext.TraceIdentifier"/> when there is no trace.
    /// </summary>
    /// <param name="context">The request.</param>
    /// <returns>The trace id.</returns>
    public static string CurrentTraceId(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Activity.Current is { } activity && activity.TraceId != default
            ? activity.TraceId.ToHexString()
            : context.TraceIdentifier;
    }

    private static async Task WriteProblemAsync(HttpContext context, ProblemDetails problem, string correlationId)
    {
        // RFC 9457 'instance': the path only, because the query string can carry PII.
        problem.Instance = $"{context.Request.PathBase}{context.Request.Path}";
        problem.Extensions[TraceIdKey] = CurrentTraceId(context);
        problem.Extensions[CorrelationIdKey] = correlationId;

        context.Response.StatusCode = problem.Status!.Value;
        context.Response.ContentType = "application/problem+json";
        await context.Response.WriteAsync(JsonSerializer.Serialize(problem, JsonDefaults.Options));
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Unhandled exception, answered with status {StatusCode}. CorrelationId: {CorrelationId}")]
    private static partial void LogUnhandledException(ILogger logger, Exception exception, int statusCode, string correlationId);
}
