using CareBridge.BuildingBlocks.Data;
using CareBridge.BuildingBlocks.Data.Migrations;
using Data.Sample.Persistence;

var builder = Host.CreateApplicationBuilder(args);

builder.AddServiceDefaults();
builder.AddCareBridgeDbContext<SampleDbContext>(SampleDbContext.ConnectionName);
builder.AddMigrationWorker<SampleDbContext>()
    .AddSeeder<SampleSeeder>();

// 0 when the migrations and seeders succeeded, 1 otherwise: the AppHost's WaitForCompletion checks it.
return await builder.Build().RunMigrationWorkerAsync();
