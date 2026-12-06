using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace CareBridge.BuildingBlocks.Fhir;

/// <summary>Registers and maps a context's FHIR R4 facade (ADR-022) next to its REST API.</summary>
public static class FhirHostingExtensions
{
    /// <summary>
    /// Registers the <c>OperationOutcome</c> writer for the problems of <c>/fhir/r4</c> requests, ahead of ASP.NET Core's
    /// ProblemDetails writer (<see cref="FhirProblemDetailsWriter"/>), so every error of the facade is an
    /// <c>OperationOutcome</c> and the REST API keeps its ProblemDetails.
    /// </summary>
    /// <param name="services">The services.</param>
    /// <returns>The same services.</returns>
    public static IServiceCollection AddCareBridgeFhir(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        if (!services.Any(descriptor => descriptor.ImplementationType == typeof(FhirProblemDetailsWriter)))
        {
            services.Insert(0, ServiceDescriptor.Singleton<IProblemDetailsWriter, FhirProblemDetailsWriter>());
        }

        return services;
    }

    /// <summary>
    /// Maps the facade's group at <see cref="FhirConventions.BasePath"/>, outside the versioned REST API and its OpenAPI
    /// document: a FHIR client learns the facade from the CapabilityStatement (<c>GET /fhir/r4/metadata</c>), and the SPA's
    /// generated clients do not change. Every endpoint added to the group still requires exactly one permission.
    /// </summary>
    /// <param name="app">The endpoints.</param>
    /// <returns>The group.</returns>
    public static RouteGroupBuilder MapCareBridgeFhir(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        return app.MapGroup(FhirConventions.BasePath).ExcludeFromDescription();
    }
}
