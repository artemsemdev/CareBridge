using CareBridge.BuildingBlocks.Api.Concurrency;
using CareBridge.BuildingBlocks.Api.Idempotency;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;

namespace CareBridge.BuildingBlocks.Api.OpenApi;

/// <summary>Document and operation transformers shared by every CareBridge OpenAPI document.</summary>
internal static class CareBridgeOpenApiTransformers
{
    /// <summary>Sets the document title to the service name and the version to the document name (<c>v1</c>).</summary>
    public static Task ApplyDocumentInfo(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        var options = context.ApplicationServices.GetRequiredService<IOptions<CareBridgeApiOptions>>().Value;
        var environment = context.ApplicationServices.GetRequiredService<IHostEnvironment>();

        document.Info ??= new OpenApiInfo();
        document.Info.Title = options.ServiceName ?? environment.ApplicationName;
        document.Info.Version = context.DocumentName;
        return Task.CompletedTask;
    }

    /// <summary>Describes the <c>Idempotency-Key</c> request header on endpoints that use <c>WithIdempotency()</c>.</summary>
    public static Task ApplyIdempotencyHeader(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        var metadata = context.Description.ActionDescriptor.EndpointMetadata.OfType<IdempotencyMetadata>().LastOrDefault();
        if (metadata is null)
        {
            return Task.CompletedTask;
        }

        operation.Parameters ??= [];
        operation.Parameters.Add(new OpenApiParameter
        {
            Name = IdempotencyMetadata.HeaderName,
            In = ParameterLocation.Header,
            Required = metadata.Required,
            Description =
                "A client-generated unique key (for example a UUID) that makes retries of this request safe. "
                + "A repeat with the same key and request replays the first response; the same key with a different "
                + "request returns 422.",
            Schema = new OpenApiSchema { Type = JsonSchemaType.String, MinLength = 1, MaxLength = 255 },
        });

        return Task.CompletedTask;
    }

    /// <summary>
    /// Describes entity tags: the required <c>If-Match</c> request header on endpoints that use <c>RequireIfMatch()</c>,
    /// and the <c>ETag</c> header of the successful responses of endpoints that use <c>WithEntityTag()</c>.
    /// </summary>
    public static Task ApplyEntityTagHeaders(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        var metadata = context.Description.ActionDescriptor.EndpointMetadata;
        if (metadata.OfType<IfMatchMetadata>().Any())
        {
            operation.Parameters ??= [];
            operation.Parameters.Add(new OpenApiParameter
            {
                Name = "If-Match",
                In = ParameterLocation.Header,
                Required = true,
                Description =
                    "The ETag of the resource as the client last read it. The change is made only if it is still the current "
                    + "version: a missing header returns 428, a stale one 412.",
                Schema = new OpenApiSchema { Type = JsonSchemaType.String },
            });
        }

        if (metadata.OfType<EntityTagMetadata>().Any() && operation.Responses is { } responses)
        {
            foreach (var (status, response) in responses)
            {
                if (status.StartsWith('2') && response is OpenApiResponse success)
                {
                    success.Headers ??= new Dictionary<string, IOpenApiHeader>();
                    success.Headers["ETag"] = new OpenApiHeader
                    {
                        Description = "The version of the resource, a strong entity tag. Send it back in If-Match to change the resource.",
                        Schema = new OpenApiSchema { Type = JsonSchemaType.String },
                    };
                }
            }
        }

        return Task.CompletedTask;
    }
}
