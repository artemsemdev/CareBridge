using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Hl7.Fhir.Model;
using Hl7.Fhir.Utility;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace CareBridge.BuildingBlocks.Fhir;

/// <summary>
/// Builds the <c>OperationOutcome</c> resources the facade answers errors with (ADR-022). Like the REST API's
/// ProblemDetails, an outcome never echoes a value the client sent (a quoted value in a parser message is withheld), and
/// it carries the request's W3C trace id in the <see cref="FhirConventions.TraceIdExtension"/> extension.
/// </summary>
public static partial class OperationOutcomes
{
    /// <summary>What replaces a quoted value of the request in a parser message.</summary>
    public const string WithheldValue = "'(value withheld)'";

    /// <summary>An error issue.</summary>
    /// <param name="code">The issue type.</param>
    /// <param name="diagnostics">What is wrong, in a sentence.</param>
    /// <param name="expression">The FHIRPath of the element at fault, if any.</param>
    /// <returns>The issue.</returns>
    public static OperationOutcome.IssueComponent Error(OperationOutcome.IssueType code, string diagnostics, string? expression = null) => new()
    {
        Severity = OperationOutcome.IssueSeverity.Error,
        Code = code,
        Diagnostics = diagnostics,
        Expression = expression is null ? [] : [expression],
    };

    /// <summary>An outcome of one informational issue, for the entries of a transaction response.</summary>
    /// <param name="diagnostics">What happened.</param>
    /// <returns>The outcome.</returns>
    public static OperationOutcome Information(string diagnostics) => new()
    {
        Issue =
        [
            new OperationOutcome.IssueComponent
            {
                Severity = OperationOutcome.IssueSeverity.Information,
                Code = OperationOutcome.IssueType.Informational,
                Diagnostics = diagnostics,
            },
        ],
    };

    /// <summary>An outcome of the given issues.</summary>
    /// <param name="issues">The issues.</param>
    /// <returns>The outcome.</returns>
    public static OperationOutcome Of(IEnumerable<OperationOutcome.IssueComponent> issues) => new() { Issue = [.. issues] };

    /// <summary>
    /// Turns the Firely SDK's parsing and validation issues into outcome issues: the element's path as the expression and
    /// the SDK's message, prefixed with its error code, without the location (the expression has it) and without any
    /// quoted value that is not part of the path.
    /// </summary>
    /// <param name="exceptions">The SDK's issues.</param>
    /// <returns>The outcome issues.</returns>
    public static IEnumerable<OperationOutcome.IssueComponent> FromFirely(IEnumerable<CodedException> exceptions)
    {
        ArgumentNullException.ThrowIfNull(exceptions);

        foreach (var exception in exceptions)
        {
            var (path, type) = FirelyIssues.Describe(exception);
            yield return Error(type, $"{exception.ErrorCode}: {WithoutValues(exception.Message, path)}", path);
        }
    }

    /// <summary>
    /// Turns a ProblemDetails that ASP.NET Core or a building block produced for a facade request (a 401, a 403, a 404, an
    /// <c>Idempotency-Key</c> problem, an unhandled exception) into an outcome: one issue per validation error, else one
    /// for the problem's detail.
    /// </summary>
    /// <param name="problem">The problem.</param>
    /// <param name="status">Its HTTP status.</param>
    /// <returns>The outcome.</returns>
    public static OperationOutcome FromProblem(ProblemDetails problem, int status)
    {
        ArgumentNullException.ThrowIfNull(problem);

        var code = IssueTypeFor(status);
        if (problem is HttpValidationProblemDetails { Errors.Count: > 0 } validation)
        {
            return Of(validation.Errors.SelectMany(field => field.Value.Select(message => Error(code, $"{field.Key}: {message}"))));
        }

        var text = problem.Detail ?? problem.Title ?? $"The request failed with status {status.ToString(CultureInfo.InvariantCulture)}.";
        return Of([Error(code, text)]);
    }

    /// <summary>The issue type of an HTTP error status.</summary>
    /// <param name="status">The status.</param>
    /// <returns>The issue type.</returns>
    public static OperationOutcome.IssueType IssueTypeFor(int status) => status switch
    {
        StatusCodes.Status400BadRequest => OperationOutcome.IssueType.Invalid,
        StatusCodes.Status401Unauthorized => OperationOutcome.IssueType.Login,
        StatusCodes.Status403Forbidden => OperationOutcome.IssueType.Forbidden,
        StatusCodes.Status404NotFound => OperationOutcome.IssueType.NotFound,
        StatusCodes.Status405MethodNotAllowed or StatusCodes.Status406NotAcceptable or StatusCodes.Status415UnsupportedMediaType
            => OperationOutcome.IssueType.NotSupported,
        StatusCodes.Status409Conflict or StatusCodes.Status412PreconditionFailed => OperationOutcome.IssueType.Conflict,
        StatusCodes.Status413PayloadTooLarge => OperationOutcome.IssueType.TooCostly,
        StatusCodes.Status422UnprocessableEntity => OperationOutcome.IssueType.Processing,
        StatusCodes.Status429TooManyRequests => OperationOutcome.IssueType.Throttled,
        StatusCodes.Status503ServiceUnavailable => OperationOutcome.IssueType.Transient,
        StatusCodes.Status504GatewayTimeout => OperationOutcome.IssueType.Timeout,
        >= StatusCodes.Status500InternalServerError => OperationOutcome.IssueType.Exception,
        _ => OperationOutcome.IssueType.Processing,
    };

    /// <summary>Adds the request's W3C trace id to an outcome, the same id the REST API's problems carry as <c>traceId</c>.</summary>
    /// <param name="outcome">The outcome.</param>
    /// <param name="httpContext">The request.</param>
    public static void AddTraceId(OperationOutcome outcome, HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        ArgumentNullException.ThrowIfNull(httpContext);

        var traceId = Activity.Current is { } activity && activity.TraceId != default
            ? activity.TraceId.ToHexString()
            : httpContext.TraceIdentifier;
        outcome.Extension.RemoveAll(extension => extension.Url == FhirConventions.TraceIdExtension);
        outcome.Extension.Add(new Extension(FhirConventions.TraceIdExtension, new FhirString(traceId)));
    }

    /// <summary>
    /// Removes the location suffix of a Firely message (<c>At Bundle.entry[0]..., line 1, position 9.</c>) and withholds
    /// every quoted text that is not part of the element's path: element names stay, the values the client sent do not.
    /// </summary>
    /// <param name="message">The SDK's message.</param>
    /// <param name="path">The element's path.</param>
    /// <returns>The message for the outcome.</returns>
    internal static string WithoutValues(string message, string? path)
    {
        ArgumentNullException.ThrowIfNull(message);

        var location = message.LastIndexOf(" At ", StringComparison.Ordinal);
        var text = location > 0 ? message[..location] : message;
        return Quoted().Replace(text, match =>
            path is not null && match.Groups[1].Value.Length > 0 && path.Contains(match.Groups[1].Value, StringComparison.Ordinal)
                ? match.Value
                : WithheldValue);
    }

    [GeneratedRegex("'([^']*)'", RegexOptions.CultureInvariant)]
    private static partial Regex Quoted();
}
