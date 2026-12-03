using CareBridge.BuildingBlocks.Api;
using CareBridge.BuildingBlocks.Security;
using CareManagement.Api.Features;
using CareManagement.Api.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

// OpenTelemetry logs, metrics and traces (exported to the Aspire dashboard), health checks, HttpClient resilience and
// service discovery (CareBridge.ServiceDefaults, docs/developer/observability.md).
builder.AddServiceDefaults();

// ProblemDetails for every error, the exception handler, the v1 OpenAPI document, cursor pagination and the
// Idempotency-Key store (CareBridge.BuildingBlocks.Api, docs/developer/api-conventions.md).
builder.AddCareBridgeApi();

// Zero trust (ADR-018): the JwtBearer handler validates every token itself (CareBridge:Security: the authority, this
// context's audience, the BFF as the only authorized party), one policy per permission, and a fallback policy that
// denies anonymous callers everywhere except the health probes. The AppHost passes the settings
// (WithCareBridgeIdentity); without them the service does not start (docs/developer/security.md).
builder.AddCareBridgeSecurity();

// Built-in Minimal API validation (DataAnnotations, IValidatableObject, async rules). It must be called here:
// the validation source generator only sees the endpoint types of the assembly that calls AddValidation.
builder.Services.AddValidation();

// The DbContext, messaging through the transactional outbox, and the context's meter (Infrastructure/).
builder.AddInfrastructure();
builder.Services.AddFeatures();

var app = builder.Build();

// Exception handler and status-code pages (ProblemDetails), plus OpenAPI and Scalar (/scalar) in Development.
app.UseCareBridgeApi();

// Authentication and authorization, before the idempotency middleware, so a rejected request never reserves a key.
app.UseCareBridgeSecurity();
app.UseCareBridgeIdempotency();

// /health/live and /health/ready, the probes of the AppHost and Azure Container Apps: the only anonymous endpoints.
app.MapDefaultEndpoints();
app.MapFeatures();

app.Run();
