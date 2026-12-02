using BuildingBlocks.Api.SampleApi.Widgets;
using CareBridge.BuildingBlocks.Api;
using CareBridge.BuildingBlocks.Api.Endpoints;

var builder = WebApplication.CreateBuilder(args);

builder.AddCareBridgeApi(options => options.ServiceName = "SampleApi");
builder.Services.AddCareBridgeOpenApiDocument(ApiVersioning.DocumentName(2));
builder.Services.AddValidation();
builder.Services.AddSingleton<WidgetStore>();

var app = builder.Build();

app.UseCareBridgeApi();
app.UseCareBridgeIdempotency();

app.MapApiVersion(1).MapEndpointGroup<WidgetsEndpointGroup>();
app.MapApiVersion(1).MapEndpointGroup<DiagnosticsEndpointGroup>();
app.MapApiVersion(2).MapEndpointGroup<WidgetsV2EndpointGroup>();

app.Run();
