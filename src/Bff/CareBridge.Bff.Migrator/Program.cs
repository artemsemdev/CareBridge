using CareBridge.Bff.Persistence;
using CareBridge.BuildingBlocks.Data;
using CareBridge.BuildingBlocks.Data.Migrations;

var builder = Host.CreateApplicationBuilder(args);

builder.AddServiceDefaults();
builder.AddCareBridgeDbContext<BffDbContext>(BffDbContext.ConnectionName);
builder.AddMigrationWorker<BffDbContext>();

// 0 when the migrations succeeded, 1 otherwise: the AppHost's WaitForCompletion checks it.
return await builder.Build().RunMigrationWorkerAsync();
