namespace CareBridge.DeviceSimulator;

/// <summary>
/// The remote-monitoring device simulator (#73): plays the demo patients' scenarios and records their readings through
/// the monitoring batch API with its own client credentials identity. See README.md.
/// </summary>
/// <remarks>
/// A slim web host only for the ServiceDefaults health probes (<c>/health/live</c>, <c>/health/ready</c>), which the AppHost
/// and Azure Container Apps call. It has no other endpoint. A named class rather than top-level statements, so the tests,
/// which also host the monitoring API's top-level <c>Program</c>, can reference both.
/// </remarks>
internal static class Program
{
    private static async Task Main(string[] args)
    {
        var builder = WebApplication.CreateSlimBuilder(args);
        builder.AddServiceDefaults();
        builder.AddDeviceSimulator();

        var app = builder.Build();
        app.MapDefaultEndpoints();

        await app.RunAsync();
    }
}
