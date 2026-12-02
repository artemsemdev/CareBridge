using System.Runtime.InteropServices;
using Aspire.Hosting.ApplicationModel;

var builder = DistributedApplication.CreateBuilder(args);

// PostgreSQL: one server, one database per bounded context. The password is an Aspire-generated
// parameter (stored in user secrets), never a literal in source control.
var postgres = builder.AddPostgres("postgres");
var intakeDb = postgres.AddDatabase("intakedb");
var consumerDb = postgres.AddDatabase("consumerdb");

// Azure Service Bus: the emulator locally, a real namespace when deployed (azd / Bicep).
// Topology convention: one topic per integration event, one subscription per consuming context.
// The emulator cannot create entities at runtime from a data-plane client, so the topology is
// declared here and Aspire renders it into the emulator's Config.json.
var serviceBus = builder.AddAzureServiceBus("messaging").RunAsEmulator();

var intakeRegistered = serviceBus.AddServiceBusTopic("intake-registered");
intakeRegistered.AddServiceBusSubscription("intake-registered-consumer", "consumer")
    .WithProperties(s => s.MaxDeliveryCount = 10);

var followUpDue = serviceBus.AddServiceBusTopic("intake-follow-up-due");
followUpDue.AddServiceBusSubscription("intake-follow-up-due-consumer", "consumer")
    .WithProperties(s => s.MaxDeliveryCount = 10);

// Apple Silicon workaround (README finding F-1): the emulator's SQL Server sidecar image is amd64-only
// and segfaults under Docker Desktop's QEMU emulation. Swap it for Azure SQL Edge (native arm64).
if (RuntimeInformation.OSArchitecture == Architecture.Arm64 && builder.Configuration["Spike:KeepEmulatorSqlImage"] != "true")
{
    builder.Eventing.Subscribe<BeforeStartEvent>((e, _) =>
    {
        foreach (var resource in e.Model.Resources.OfType<ContainerResource>())
        {
            if (resource.TryGetLastAnnotation<ContainerImageAnnotation>(out var image) && image.Image.Contains("mssql", StringComparison.Ordinal))
            {
                image.Registry = "mcr.microsoft.com";
                image.Image = "azure-sql-edge";
                image.Tag = "latest";
            }
        }

        return Task.CompletedTask;
    });
}

builder.AddProject<Projects.MessagingSpike_Intake>("intake")
    .WithHttpEndpoint() // launchSettings.json is gitignored in this repo, so declare the endpoint here
    .WithReference(intakeDb).WaitFor(intakeDb)
    .WithReference(serviceBus).WaitFor(serviceBus);

builder.AddProject<Projects.MessagingSpike_Consumer>("consumer")
    .WithHttpEndpoint()
    .WithReference(consumerDb).WaitFor(consumerDb)
    .WithReference(serviceBus).WaitFor(serviceBus);

builder.Build().Run();
