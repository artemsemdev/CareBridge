using CareBridge.BuildingBlocks.Api;
using SampleContext.Api.Features;
using SampleContext.Api.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

// TODO(#37): builder.AddServiceDefaults(); — wire OpenTelemetry, health checks, resilience and service
// discovery once CareBridge.ServiceDefaults exists, and call app.MapDefaultEndpoints() below.

builder.Services.AddSingleton(TimeProvider.System);

// ProblemDetails for every error, the exception handler, the v1 OpenAPI document, cursor pagination and the
// Idempotency-Key store (CareBridge.BuildingBlocks.Api, docs/developer/api-conventions.md).
builder.AddCareBridgeApi();

// Built-in Minimal API validation (DataAnnotations, IValidatableObject, async rules). It must be called here:
// the validation source generator only sees the endpoint types of the assembly that calls AddValidation.
builder.Services.AddValidation();

builder.Services.AddInfrastructure();
builder.Services.AddFeatures();

var app = builder.Build();

// Exception handler and status-code pages (ProblemDetails), plus OpenAPI and Scalar (/scalar) in Development.
app.UseCareBridgeApi();

// TODO(#50): app.UseAuthentication(); app.UseAuthorization(); — before the idempotency middleware.
app.UseCareBridgeIdempotency();

app.MapFeatures();

app.Run();
