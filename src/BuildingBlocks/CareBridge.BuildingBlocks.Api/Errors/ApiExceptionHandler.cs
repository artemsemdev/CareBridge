using System.Data.Common;
using System.Globalization;
using CareBridge.BuildingBlocks.Api.Pagination;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Hosting;

namespace CareBridge.BuildingBlocks.Api.Errors;

/// <summary>
/// Turns every exception that escapes an endpoint into an RFC 9457 problem response:
/// <list type="bullet">
///   <item><see cref="InvalidPageRequestException"/> (tampered cursor, bad page size) becomes a <c>400</c> validation problem.</item>
///   <item><see cref="BadHttpRequestException"/> (malformed JSON, a missing required parameter) keeps its status code.</item>
///   <item>
///     A transient database failure (a <see cref="DbException"/> with <see cref="DbException.IsTransient"/>, anywhere in the
///     exception chain: the server is restarting or unreachable) becomes a <c>503</c> with <c>Retry-After</c>, so a client
///     retries later instead of reporting a bug (#92). Writes are safe to retry with the same <c>Idempotency-Key</c>.
///   </item>
///   <item>Anything else becomes a <c>500</c>.</item>
/// </list>
/// Outside Development the response never contains the exception message, type or stack trace.
/// The exception itself is logged by <c>ExceptionHandlerMiddleware</c>.
/// </summary>
internal sealed class ApiExceptionHandler(IProblemDetailsService problemDetailsService, IHostEnvironment environment)
    : IExceptionHandler
{
    /// <summary>How long a client waits before retrying after a transient database failure.</summary>
    internal static readonly TimeSpan DatabaseRetryAfter = TimeSpan.FromSeconds(5);

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var problem = CreateProblem(exception, environment.IsDevelopment());
        httpContext.Response.StatusCode = problem.Status ?? StatusCodes.Status500InternalServerError;
        if (problem.Status == StatusCodes.Status503ServiceUnavailable)
        {
            httpContext.Response.Headers.RetryAfter = ((int)DatabaseRetryAfter.TotalSeconds).ToString(CultureInfo.InvariantCulture);
        }

        var context = new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = problem,
            Exception = exception,
        };

        if (await problemDetailsService.TryWriteAsync(context))
        {
            return true;
        }

        // No writer accepted the request's Accept header (for example 'text/html'). The API still answers with
        // problem+json rather than letting the exception fall through to a non-JSON error page.
        ProblemDetailsEnricher.Enrich(context);
        await httpContext.Response.WriteAsJsonAsync(
            problem, problem.GetType(), options: null, contentType: "application/problem+json", cancellationToken);
        return true;
    }

    internal static ProblemDetails CreateProblem(Exception exception, bool includeExceptionDetails)
    {
        switch (exception)
        {
            case InvalidPageRequestException invalidPage:
                return new HttpValidationProblemDetails(
                    new Dictionary<string, string[]>(StringComparer.Ordinal)
                    {
                        [invalidPage.ParameterName] = [invalidPage.Message],
                    })
                {
                    Status = StatusCodes.Status400BadRequest,
                };

            case BadHttpRequestException badRequest:
                return new ProblemDetails
                {
                    Status = badRequest.StatusCode,
                    Title = ReasonPhrases.GetReasonPhrase(badRequest.StatusCode),
                    Detail = includeExceptionDetails ? badRequest.Message : "The request could not be read.",
                };

            case var transient when IsTransientDatabaseFailure(transient):
                return new ProblemDetails
                {
                    Status = StatusCodes.Status503ServiceUnavailable,
                    Title = "Service temporarily unavailable",
                    Detail = includeExceptionDetails
                        ? transient.Message
                        : "The service's database is briefly unavailable. Retry the request shortly.",
                };

            default:
                var problem = new ProblemDetails
                {
                    Status = StatusCodes.Status500InternalServerError,
                    Title = "An unexpected error occurred.",
                    Detail = includeExceptionDetails ? exception.Message : null,
                };

                if (includeExceptionDetails)
                {
                    problem.Extensions["exception"] = new Dictionary<string, string?>(StringComparer.Ordinal)
                    {
                        ["type"] = exception.GetType().FullName,
                        ["stackTrace"] = exception.StackTrace,
                    };
                }

                return problem;
        }
    }

    /// <summary>Whether the exception, or one it wraps, is a database failure that may succeed when retried.</summary>
    internal static bool IsTransientDatabaseFailure(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is DbException { IsTransient: true })
            {
                return true;
            }
        }

        return false;
    }
}
