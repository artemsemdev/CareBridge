using CareBridge.BuildingBlocks.Api.Idempotency;
using CareBridge.BuildingBlocks.Fhir;
using CareBridge.BuildingBlocks.Security;
using CareManagement.Api.Features.FhirExport;
using CareManagement.Api.Features.FhirIntake;

namespace CareManagement.Api.Features.Fhir;

/// <summary>Registers the FHIR R4 facade (ADR-022) next to the REST API.</summary>
internal static class FhirFacadeRegistration
{
    /// <summary>
    /// Registers the facade's services: the <c>OperationOutcome</c> writer for the problems of <c>/fhir/r4</c> requests
    /// (CareBridge.BuildingBlocks.Fhir), the value set intake checks diagnoses against (loaded here, so a broken value set
    /// stops the host at start), the intake handler and the care-plan export.
    /// </summary>
    /// <param name="services">The services.</param>
    /// <returns>The same services.</returns>
    public static IServiceCollection AddFhirFacade(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddCareBridgeFhir();
        services.AddSingleton(DischargeDiagnosisValueSet.Load());
        services.AddScoped<IngestDischargeBundleHandler>();
        services.AddScoped<CarePlanFhirSource>();
        return services;
    }

    /// <summary>
    /// Maps the facade under <see cref="FhirConventions.BasePath"/>, outside the versioned REST API and its OpenAPI
    /// document: a FHIR client learns the facade from <c>GET /fhir/r4/metadata</c>. Every endpoint requires exactly one
    /// permission (ADR-018 §3 and §4), declared here, and has a row in
    /// tests/CareManagement.Api.Tests/Security/AuthorizationMatrixTests.cs. Intake needs cases.write, as
    /// <c>POST /api/v1/cases</c> does; the capability statement needs cases.read; the care-plan export (#115) careplans.read,
    /// as <c>GET /api/v1/cases/{id}/care-plan</c> does.
    /// </summary>
    /// <param name="app">The endpoints.</param>
    /// <returns>The same endpoints.</returns>
    public static IEndpointRouteBuilder MapFhirFacade(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var fhir = app.MapCareBridgeFhir();

        fhir.MapGet("/metadata", static (DischargeDiagnosisValueSet valueSet) => FhirResults.Resource(FhirCapabilities.Build(valueSet)))
            .WithName("FhirCapabilities")
            .RequirePermission(Permissions.Cases.Read);

        // The FHIR transaction interaction is POST [base]; POST [base]/Bundle is the same intake under the name the BFF
        // routes by resource type.
        fhir.MapPost(string.Empty, IngestAsync)
            .WithName("FhirTransaction")
            .WithIdempotency()
            .RequirePermission(Permissions.Cases.Write);
        fhir.MapPost("/Bundle", IngestAsync)
            .WithName("FhirBundleIntake")
            .WithIdempotency()
            .RequirePermission(Permissions.Cases.Write);

        // GET [base]/CarePlan/{id} and GET [base]/CarePlan?patient:identifier=...: the read-only export (#115).
        fhir.MapFhirExport<CarePlanFhirSource>();
        return app;
    }

    private static Task<IResult> IngestAsync(HttpRequest request, IngestDischargeBundleHandler handler, CancellationToken cancellationToken) =>
        handler.HandleAsync(request, cancellationToken);
}
