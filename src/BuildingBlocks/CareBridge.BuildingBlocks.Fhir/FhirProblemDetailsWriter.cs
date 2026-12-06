using Microsoft.AspNetCore.Http;

namespace CareBridge.BuildingBlocks.Fhir;

/// <summary>
/// Writes every problem of a request under <see cref="FhirConventions.BasePath"/> as an <c>OperationOutcome</c>
/// (<c>application/fhir+json</c>) instead of ProblemDetails: the <c>401</c> and <c>403</c> of the security building block,
/// a <c>404</c> or <c>405</c> of routing, an <c>Idempotency-Key</c> problem and an unhandled exception, which all go
/// through <see cref="IProblemDetailsService"/>. The status code stays as it is. A FHIR client therefore gets an
/// <c>OperationOutcome</c> for every error of the facade, and the REST API keeps its ProblemDetails.
/// </summary>
/// <remarks>
/// <see cref="IProblemDetailsService"/> asks its writers in registration order, and ASP.NET Core's default writer accepts
/// almost any request, so this writer is registered first (<see cref="FhirHostingExtensions.AddCareBridgeFhir"/>).
/// </remarks>
internal sealed class FhirProblemDetailsWriter : IProblemDetailsWriter
{
    /// <inheritdoc />
    public bool CanWrite(ProblemDetailsContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return context.HttpContext.Request.Path.StartsWithSegments(FhirConventions.BasePath, StringComparison.OrdinalIgnoreCase);
    }

    /// <inheritdoc />
    public async ValueTask WriteAsync(ProblemDetailsContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var httpContext = context.HttpContext;
        var status = context.ProblemDetails.Status ?? httpContext.Response.StatusCode;
        await new FhirResourceResult(OperationOutcomes.FromProblem(context.ProblemDetails, status), status).ExecuteAsync(httpContext);
    }
}
