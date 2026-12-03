using CareBridge.BuildingBlocks.Data.Migrations;
using CareManagement.Migrator;

var builder = Host.CreateApplicationBuilder(args);

// Telemetry to the Aspire dashboard: the migrate, migrate-step and seed spans with the database commands under them.
builder.AddServiceDefaults();
builder.AddCareManagementMigrator();

// 0 when the migrations, the message store and the seeders succeeded, 1 otherwise: the AppHost's WaitForCompletion
// checks it, so the API starts only on an up-to-date database.
return await builder.Build().RunMigrationWorkerAsync();

// Internal, unlike the public Program that ASP.NET Core generates for WebApplicationFactory: the test projects reference
// both the Api and the Migrator, and WebApplicationFactory<Program> must name the Api.
internal sealed partial class Program;
