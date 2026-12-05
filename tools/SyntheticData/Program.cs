using System.Globalization;
using CareBridge.SyntheticData;
using CareBridge.SyntheticData.Dataset;
using CareBridge.SyntheticData.Population;

// The synthetic data generator and demo reset (#99): runs once and exits with 0 when the environment is populated, 1
// otherwise. `--plan` prints today's dataset without connecting to anything; the container image's smoke test runs it.
// See README.md.
if (args.Contains("--plan", StringComparer.Ordinal))
{
    var dataset = DemoDatasetGenerator.Generate(DemoDatasetGenerator.DefaultSeed, DateOnly.FromDateTime(DateTime.UtcNow));
    Console.WriteLine(string.Create(
        CultureInfo.InvariantCulture,
        $"Seed {dataset.Seed}, {dataset.Today:yyyy-MM-dd}: {dataset.Patients.Count} cases, {dataset.Patients.Sum(p => p.Readings.Count)} readings, "
        + $"{dataset.Patients.Sum(p => p.Episodes.Count)} alert episodes, {dataset.Patients.Sum(p => p.Tasks.Count)} manual tasks, "
        + $"{dataset.Patients.Sum(p => p.Appointments.Count)} appointments."));
    foreach (var patient in dataset.Patients.Where(p => p.Story is not null))
    {
        Console.WriteLine($"  {patient.PatientRef} {patient.CaseId} {patient.Story}");
    }

    return 0;
}

var builder = Host.CreateApplicationBuilder(args);
builder.AddServiceDefaults();
builder.AddSyntheticData();

using var host = builder.Build();
await host.StartAsync();
var logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("CareBridge.SyntheticData");
var stopping = host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;
int exitCode;
try
{
    await host.Services.GetRequiredService<DemoPopulator>().RunAsync(stopping);
    exitCode = 0;
}
#pragma warning disable CA1031 // A job reports any failure as its exit code.
catch (Exception exception)
#pragma warning restore CA1031
{
#pragma warning disable CA1848 // One message at the end of a job.
    logger.LogError(exception, "The demo data run failed.");
#pragma warning restore CA1848
    exitCode = 1;
}

await host.StopAsync();
return exitCode;
