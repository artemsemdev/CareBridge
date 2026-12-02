using SampleContext.Api.Features;
using SampleContext.Api.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

// TODO(#37): builder.AddServiceDefaults(); — wire OpenTelemetry, health checks, resilience and service
// discovery once CareBridge.ServiceDefaults exists, and call app.MapDefaultEndpoints() below.

builder.Services.AddProblemDetails();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddInfrastructure();
builder.Services.AddFeatures();

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

app.MapFeatures();

app.Run();
