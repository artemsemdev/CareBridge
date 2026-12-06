using Hl7.Fhir.Model;
using Microsoft.AspNetCore.Http;
using Task = System.Threading.Tasks.Task;

namespace CareBridge.BuildingBlocks.Fhir;

/// <summary>The results of the facade's endpoints: a FHIR resource as <c>application/fhir+json</c>.</summary>
public static class FhirResults
{
    /// <summary>A resource with a status code.</summary>
    /// <param name="resource">The resource.</param>
    /// <param name="statusCode">The status code; <c>200</c> by default.</param>
    /// <returns>The result.</returns>
    public static IResult Resource(Resource resource, int statusCode = StatusCodes.Status200OK) => new FhirResourceResult(resource, statusCode);

    /// <summary>An error: an <c>OperationOutcome</c> of the given issues.</summary>
    /// <param name="statusCode">The status code.</param>
    /// <param name="issues">The issues.</param>
    /// <returns>The result.</returns>
    public static IResult Outcome(int statusCode, IEnumerable<OperationOutcome.IssueComponent> issues) =>
        new FhirResourceResult(OperationOutcomes.Of(issues), statusCode);

    /// <summary>An error: an <c>OperationOutcome</c> of one issue.</summary>
    /// <param name="statusCode">The status code.</param>
    /// <param name="code">The issue type.</param>
    /// <param name="diagnostics">What is wrong.</param>
    /// <returns>The result.</returns>
    public static IResult Outcome(int statusCode, OperationOutcome.IssueType code, string diagnostics) =>
        Outcome(statusCode, [OperationOutcomes.Error(code, diagnostics)]);
}

/// <summary>Writes a FHIR resource as <c>application/fhir+json</c>; an <c>OperationOutcome</c> gets the trace id.</summary>
/// <param name="resource">The resource.</param>
/// <param name="statusCode">The status code.</param>
public sealed class FhirResourceResult(Resource resource, int statusCode) : IResult, IStatusCodeHttpResult
{
    /// <inheritdoc />
    public int? StatusCode => statusCode;

    /// <summary>Gets the resource.</summary>
    public Resource Resource => resource;

    /// <inheritdoc />
    public async Task ExecuteAsync(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        if (resource is OperationOutcome outcome)
        {
            OperationOutcomes.AddTraceId(outcome, httpContext);
        }

        var body = FhirJson.Serialize(resource);
        httpContext.Response.StatusCode = statusCode;
        httpContext.Response.ContentType = FhirConventions.ContentType;
        httpContext.Response.ContentLength = body.Length;
        await httpContext.Response.Body.WriteAsync(body, httpContext.RequestAborted);
    }
}
