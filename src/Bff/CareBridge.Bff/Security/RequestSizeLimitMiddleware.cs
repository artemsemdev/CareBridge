using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace CareBridge.Bff.Security;

/// <summary>
/// Rejects a request whose declared body is larger than <c>Bff:MaxRequestBodySize</c> with <c>413</c> and
/// ProblemDetails before it is read or proxied, and caps chunked bodies at the same size through Kestrel's
/// <see cref="IHttpMaxRequestBodySizeFeature"/>.
/// </summary>
internal sealed class RequestSizeLimitMiddleware(RequestDelegate next, long maxRequestBodySize)
{
    public Task InvokeAsync(HttpContext context)
    {
        if (context.Request.ContentLength > maxRequestBodySize)
        {
            return BffProblems.WriteAsync(
                context,
                StatusCodes.Status413PayloadTooLarge,
                "Request body too large",
                $"The request body may be at most {maxRequestBodySize} bytes.");
        }

        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } feature)
        {
            feature.MaxRequestBodySize = maxRequestBodySize;
        }

        return next(context);
    }
}
