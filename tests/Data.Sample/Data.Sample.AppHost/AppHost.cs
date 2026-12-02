using CareBridge.Hosting;

var builder = DistributedApplication.CreateBuilder(args);

// Throwaway data: no volume, so the generated password never meets an old data directory.
builder.AddCareBridgePostgres(persistData: false);

// Database "data_sample" (resource data-sample-db), migrator data-sample-migrator, API data-sample.
builder.AddCareBridgeContext(
    "data-sample",
    apiProjectPath: "../Data.Sample.Api/Data.Sample.Api.csproj",
    migratorProjectPath: "../Data.Sample.Migrator/Data.Sample.Migrator.csproj");

builder.Build().Run();
