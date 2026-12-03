using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Api.Errors;
using CareBridge.BuildingBlocks.Api.Idempotency;
using CareBridge.BuildingBlocks.Api.OpenApi;
using CareBridge.BuildingBlocks.Api.Pagination;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;
using Scalar.AspNetCore;

namespace CareBridge.BuildingBlocks.Api;

/// <summary>Registers and wires the API building block in a context's <c>Program.cs</c>.</summary>
public static class ApiHostingExtensions
{
    /// <summary>
    /// Registers the API conventions: RFC 9457 ProblemDetails with <c>traceId</c> and <c>instance</c> for every error,
    /// the exception handler, the <c>v1</c> OpenAPI document, cursor pagination and the in-memory
    /// <see cref="IIdempotencyStore"/>.
    /// </summary>
    /// <remarks>
    /// Call <c>builder.Services.AddValidation()</c> in the context's own <c>Program.cs</c> as well. The validation
    /// source generator only discovers endpoint parameter types in the assembly that calls <c>AddValidation</c>,
    /// so this building block cannot call it on the context's behalf.
    /// </remarks>
    /// <typeparam name="TBuilder">The host builder type.</typeparam>
    /// <param name="builder">The host builder.</param>
    /// <param name="configure">Optional code configuration, applied after the <c>CareBridge:Api</c> section.</param>
    /// <returns>The host builder.</returns>
    public static TBuilder AddCareBridgeApi<TBuilder>(this TBuilder builder, Action<CareBridgeApiOptions>? configure = null)
        where TBuilder : IHostApplicationBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        var services = builder.Services;

        var options = services.AddOptions<CareBridgeApiOptions>().BindConfiguration(CareBridgeApiOptions.SectionName);
        if (configure is not null)
        {
            options.Configure(configure);
        }

        options
            .Validate(o => o.Pagination.DefaultPageSize >= 1 && o.Pagination.DefaultPageSize <= o.Pagination.MaxPageSize,
                "CareBridge:Api:Pagination:DefaultPageSize must be between 1 and MaxPageSize.")
            .Validate(o => o.Pagination.CursorSigningKey is null || IsValidSigningKey(o.Pagination.CursorSigningKey),
                $"CareBridge:Api:Pagination:CursorSigningKey must be base64 and at least {PaginationOptions.MinimumSigningKeyBytes} bytes long.")
            .Validate(o => o.Idempotency.Retention > TimeSpan.Zero && o.Idempotency.InFlightTimeout > TimeSpan.Zero,
                "CareBridge:Api:Idempotency:Retention and InFlightTimeout must be positive.")
            .ValidateOnStart();

        services.AddProblemDetails(problemDetails => problemDetails.CustomizeProblemDetails = ProblemDetailsEnricher.Enrich);
        services.AddExceptionHandler<ApiExceptionHandler>();

        services.AddCareBridgeOpenApiDocument(ApiVersioning.DocumentName(1));

        services.TryAddSingleton(TimeProvider.System);
        services.AddDataProtection();
        services.TryAddSingleton<ICursorProtector>(CreateCursorProtector);
        services.TryAddSingleton<CursorCodec>();
        services.TryAddSingleton<CursorPaginator>();
        services.TryAddSingleton<IIdempotencyStore, InMemoryIdempotencyStore>();

        return builder;
    }

    /// <summary>
    /// Registers an OpenAPI 3.1 document named <paramref name="documentName"/> (for example <c>v2</c>, next to a
    /// <c>MapApiVersion(2)</c> group). <see cref="AddCareBridgeApi{TBuilder}"/> already registers <c>v1</c>.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="documentName">The document name, which is also the version group name.</param>
    /// <returns>The service collection.</returns>
    public static IServiceCollection AddCareBridgeOpenApiDocument(this IServiceCollection services, string documentName)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(documentName);

        // OpenAPI 3.1 rather than the .NET 11 default 3.2: Scalar, Kiota, Spectral and most CI diff tools read 3.1,
        // and the build-time generator is pinned to the same version (OpenApiGenerateDocumentsOptions).
        return services.AddOpenApi(documentName, openApi =>
        {
            openApi.OpenApiVersion = OpenApiSpecVersion.OpenApi3_1;
            openApi.AddDocumentTransformer(CareBridgeOpenApiTransformers.ApplyDocumentInfo);
            openApi.AddOperationTransformer(CareBridgeOpenApiTransformers.ApplyIdempotencyHeader);
            openApi.AddOperationTransformer(CareBridgeOpenApiTransformers.ApplyEntityTagHeaders);
        });
    }

    /// <summary>
    /// Adds the API middleware and documentation endpoints. Call it right after <c>builder.Build()</c>:
    /// <list type="bullet">
    ///   <item>the exception handler, which turns unhandled exceptions into ProblemDetails;</item>
    ///   <item>status-code pages, which give body-less error responses (for example an unmatched route) a ProblemDetails body;</item>
    ///   <item>in Development only, the OpenAPI document at <c>/openapi/{documentName}.json</c> and the Scalar UI at <c>/scalar</c>.</item>
    /// </list>
    /// </summary>
    /// <param name="app">The web application.</param>
    /// <returns>The web application.</returns>
    public static WebApplication UseCareBridgeApi(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.UseExceptionHandler();
        app.UseStatusCodePages();

        if (app.Environment.IsDevelopment())
        {
            var options = app.Services.GetRequiredService<IOptions<CareBridgeApiOptions>>().Value;

            app.MapOpenApi();
            app.MapScalarApiReference(scalar => scalar.WithTitle(options.ServiceName ?? app.Environment.ApplicationName));
        }

        return app;
    }

    /// <summary>
    /// Adds the <c>Idempotency-Key</c> middleware for endpoints marked with
    /// <see cref="IdempotencyEndpointExtensions.WithIdempotency"/>. Call it after <c>UseAuthentication()</c> and
    /// <c>UseAuthorization()</c> (so keys are scoped to the caller and rejected requests never reserve a key) and
    /// before the endpoints run. Endpoints marked with <c>WithIdempotency()</c> fail with a <c>500</c> if it is missing.
    /// </summary>
    /// <param name="app">The application builder.</param>
    /// <returns>The application builder.</returns>
    public static IApplicationBuilder UseCareBridgeIdempotency(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.UseMiddleware<IdempotencyMiddleware>();
    }

    private static ICursorProtector CreateCursorProtector(IServiceProvider services)
    {
        var signingKey = services.GetRequiredService<IOptions<CareBridgeApiOptions>>().Value.Pagination.CursorSigningKey;

        return string.IsNullOrEmpty(signingKey)
            ? new DataProtectionCursorProtector(services.GetRequiredService<IDataProtectionProvider>())
            : new HmacCursorProtector(Convert.FromBase64String(signingKey));
    }

    private static bool IsValidSigningKey(string value)
    {
        var buffer = new byte[value.Length];
        return Convert.TryFromBase64String(value, buffer, out var written)
            && written >= PaginationOptions.MinimumSigningKeyBytes;
    }
}
