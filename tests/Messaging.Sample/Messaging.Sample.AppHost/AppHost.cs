using System.Runtime.InteropServices;
using CareBridge.Hosting;
using Messaging.Sample.Contracts;

var builder = DistributedApplication.CreateBuilder(args);

// Throwaway data: no volume, so the generated password never meets an old data directory.
builder.AddCareBridgePostgres(persistData: false);

// Service Bus emulator. Topology: one topic per event version, one subscription per consuming context. The services
// only send and receive; this declaration is rendered into the emulator's Config.json.
var serviceBus = builder.AddCareBridgeServiceBus(useAzureSqlEdge: RuntimeInformation.OSArchitecture == Architecture.Arm64);
serviceBus.AddCareBridgeIntegrationEvent<IntakeRegistered>(SampleContexts.Consumer);
serviceBus.AddCareBridgeIntegrationEvent<IntakeFollowUpDue>(SampleContexts.Consumer);

// Each context: database <name>-db, migrator <name>-migrator (EF Core migrations + Wolverine message store) and API.
builder.AddCareBridgeContext(
        SampleContexts.Producer,
        apiProjectPath: "../Messaging.Sample.Producer/Messaging.Sample.Producer.csproj",
        migratorProjectPath: "../Messaging.Sample.Producer.Migrator/Messaging.Sample.Producer.Migrator.csproj")
    .WithCareBridgeMessaging(serviceBus);

builder.AddCareBridgeContext(
        SampleContexts.Consumer,
        apiProjectPath: "../Messaging.Sample.Consumer/Messaging.Sample.Consumer.csproj",
        migratorProjectPath: "../Messaging.Sample.Consumer.Migrator/Messaging.Sample.Consumer.Migrator.csproj")
    .WithCareBridgeMessaging(serviceBus);

builder.Build().Run();
