using ArchFixture.Alpha.Api;
using ArchFixture.Alpha.Contracts;
using ArchFixture.Alpha.Domain;

namespace ArchFixture.Alpha.Migrator;

/// <summary>Clean: the Migrator uses its own Api, Domain and Contracts.</summary>
public static class AlphaWidgetSeeder
{
    public static AlphaWidgetCreated Seed(DateTimeOffset at) => AlphaWidgetEndpoint.Created(new AlphaWidget(Guid.Empty, "Seeded widget"), at);
}
