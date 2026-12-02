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
}
