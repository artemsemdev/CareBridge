using CareBridge.BuildingBlocks.Api;
using SampleContext.Api.Features;
using SampleContext.Api.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

// OpenTelemetry logs, metrics and traces (exported to the Aspire dashboard), health checks, HttpClient resilience and
// service discovery (CareBridge.ServiceDefaults, docs/developer/observability.md).
builder.AddServiceDefaults();

// ProblemDetails for every error, the exception handler, the v1 OpenAPI document, cursor pagination and the
// Idempotency-Key store (CareBridge.BuildingBlocks.Api, docs/developer/api-conventions.md).
builder.AddCareBridgeApi();

// Built-in Minimal API validation (DataAnnotations, IValidatableObject, async rules). It must be called here:
// the validation source generator only sees the endpoint types of the assembly that calls AddValidation.
builder.Services.AddValidation();

// The DbContext, messaging through the transactional outbox, and the context's meter (Infrastructure/).
builder.AddInfrastructure();
builder.Services.AddFeatures();

var app = builder.Build();

// Exception handler and status-code pages (ProblemDetails), plus OpenAPI and Scalar (/scalar) in Development.
app.UseCareBridgeApi();

// TODO(#50): app.UseAuthentication(); app.UseAuthorization(); — before the idempotency middleware.
app.UseCareBridgeIdempotency();

// /health/live and /health/ready, the probes of the AppHost and Azure Container Apps.
app.MapDefaultEndpoints();
app.MapFeatures();

app.Run();
