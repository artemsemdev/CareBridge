using CareBridge.Bff;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.AddCareBridgeBff();

var app = builder.Build();

app.UseCareBridgeBff();

app.Run();

/// <summary>The entry point, public for <c>WebApplicationFactory&lt;Program&gt;</c> in the BFF tests.</summary>
public partial class Program;
