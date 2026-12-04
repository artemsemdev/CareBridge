using System.Text.Json.Nodes;
using Microsoft.OpenApi;

namespace Coordination.Api.Features.Shared;

/// <summary>
/// The helpers that put examples into the OpenAPI document (<see cref="TaskApiExamples"/>, <see cref="AppointmentApiExamples"/>):
/// set a request or response example of an operation, and write the RFC 9457 problems the endpoints answer, with the
/// <c>type</c>, <c>instance</c> and <c>traceId</c> the problem details service adds.
/// </summary>
internal static class OpenApiExamples
{
    /// <summary>The JSON media type.</summary>
    public const string Json = "application/json";

    /// <summary>The problem media type.</summary>
    public const string ProblemJson = "application/problem+json";

    /// <summary>Sets the example of an operation's JSON request body.</summary>
    /// <param name="operation">The operation.</param>
    /// <param name="example">The example, JSON.</param>
    public static void SetRequestExample(OpenApiOperation operation, string example)
    {
        if (operation.RequestBody?.Content?.TryGetValue(Json, out var mediaType) is true && mediaType is OpenApiMediaType body)
        {
            body.Example = JsonNode.Parse(example);
        }
    }

    /// <summary>Sets the example of one of an operation's responses, if the operation declares it.</summary>
    /// <param name="operation">The operation.</param>
    /// <param name="status">The status code.</param>
    /// <param name="contentType">The media type.</param>
    /// <param name="example">The example, JSON.</param>
    public static void SetResponseExample(OpenApiOperation operation, string status, string contentType, string example)
    {
        if (operation.Responses?.TryGetValue(status, out var response) is true
            && response.Content?.TryGetValue(contentType, out var mediaType) is true
            && mediaType is OpenApiMediaType content)
        {
            content.Example = JsonNode.Parse(example);
        }
    }

    /// <summary>Writes a problem.</summary>
    /// <param name="status">The status code: 403, 404, 409, 412 or 428.</param>
    /// <param name="title">The title.</param>
    /// <param name="detail">The detail.</param>
    /// <param name="instance">The request path.</param>
    /// <param name="rule">The broken rule of a 403 or 409, in the <c>rule</c> extension.</param>
    /// <returns>The problem, JSON.</returns>
    public static string Problem(int status, string title, string detail, string instance, string? rule = null)
    {
        var problem = new JsonObject
        {
            ["type"] = status switch
            {
                403 => "https://tools.ietf.org/html/rfc9110#section-15.5.4",
                404 => "https://tools.ietf.org/html/rfc9110#section-15.5.5",
                409 => "https://tools.ietf.org/html/rfc9110#section-15.5.10",
                412 => "https://tools.ietf.org/html/rfc9110#section-15.5.13",
                _ => "https://tools.ietf.org/html/rfc6585#section-3",
            },
            ["title"] = title,
            ["status"] = status,
            ["detail"] = detail,
            ["instance"] = instance,
            ["traceId"] = "4bf92f3577b34da6a3ce929d0e0e4736",
        };
        if (rule is not null)
        {
            problem[DomainProblems.RuleExtension] = rule;
        }

        return problem.ToJsonString();
    }

    /// <summary>Writes a <c>400</c> validation problem for one field.</summary>
    /// <param name="field">The field, in camelCase.</param>
    /// <param name="problem">What is wrong with it.</param>
    /// <param name="instance">The request path.</param>
    /// <returns>The problem, JSON.</returns>
    public static string ValidationProblem(string field, string problem, string instance) =>
        new JsonObject
        {
            ["type"] = "https://tools.ietf.org/html/rfc9110#section-15.5.1",
            ["title"] = "One or more validation errors occurred.",
            ["status"] = 400,
            ["errors"] = new JsonObject { [field] = new JsonArray(problem) },
            ["instance"] = instance,
            ["traceId"] = "4bf92f3577b34da6a3ce929d0e0e4736",
        }.ToJsonString();
}
