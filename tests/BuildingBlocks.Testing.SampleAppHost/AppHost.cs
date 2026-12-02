// A one-resource AppHost for the AspireAppFixture self-tests: a PostgreSQL server with one database.
// Aspire generates the superuser password as a secret parameter; nothing is committed.
var builder = DistributedApplication.CreateBuilder(args);

builder.AddPostgres("probe-postgres").AddDatabase("probe-db");

await builder.Build().RunAsync().ConfigureAwait(false);
