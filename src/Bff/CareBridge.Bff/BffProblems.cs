using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace CareBridge.Bff;

/// <summary>RFC 9457 ProblemDetails responses written by the BFF's middleware.</summary>
internal static class BffProblems
{
    /// <summary>Writes a problem response, unless the response has already started.</summary>
    /// <param name="httpContext">The request.</param>
    /// <param name="statusCode">The status code.</param>
    /// <param name="title">A short, fixed summary.</param>
    /// <param name="detail">What happened, safe to show to the user.</param>
    /// <returns>A task.</returns>
    public static async Task WriteAsync(HttpContext httpContext, int statusCode, string title, string detail)
    {
        if (httpContext.Response.HasStarted)
        {
            return;
        }

        httpContext.Response.StatusCode = statusCode;
        httpContext.Response.Headers.CacheControl = "no-store";

        var problemDetails = httpContext.RequestServices.GetRequiredService<IProblemDetailsService>();
        await problemDetails.WriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = new ProblemDetails { Status = statusCode, Title = title, Detail = detail },
        }).ConfigureAwait(false);
    }

    /// <summary>Adds the instance and the W3C trace id to every problem, as the API building block does.</summary>
    /// <param name="context">The context.</param>
    public static void Customize(ProblemDetailsContext context)
    {
        var request = context.HttpContext.Request;
        context.ProblemDetails.Instance ??= $"{request.PathBase}{request.Path}";
        context.ProblemDetails.Extensions["traceId"] = Activity.Current is { } activity && activity.TraceId != default
            ? activity.TraceId.ToHexString()
            : context.HttpContext.TraceIdentifier;
    }
}
