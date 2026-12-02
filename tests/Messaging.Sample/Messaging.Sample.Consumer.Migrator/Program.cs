using CareBridge.BuildingBlocks.Data.Migrations;
using Messaging.Sample.Consumer;

var builder = Host.CreateApplicationBuilder(args);

builder.AddServiceDefaults();
builder.AddConsumerMigration();

// 0 when the migrations and the message store succeeded, 1 otherwise: the AppHost's WaitForCompletion checks it.
return await builder.Build().RunMigrationWorkerAsync();
