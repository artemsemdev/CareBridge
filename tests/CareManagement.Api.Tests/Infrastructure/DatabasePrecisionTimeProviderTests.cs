using CareBridge.BuildingBlocks.Testing.Categories;
using CareManagement.Api.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace CareManagement.Api.Tests.Infrastructure;

/// <summary>
/// The host's clock has PostgreSQL's microsecond precision, so a command's response and the next read of the same row
/// carry the same timestamps (a Linux clock has 100-nanosecond ticks).
/// </summary>
[Collection(CareManagementApiTestGroup.Name)]
public sealed class DatabasePrecisionTimeProviderTests(CareManagementApiFactory factory)
{
    private static readonly DateTimeOffset SubMicrosecond = new DateTimeOffset(2026, 12, 3, 3, 5, 19, TimeSpan.Zero).AddTicks(1_234_567);

    [Fact]
    public void GetUtcNow_WithSubMicrosecondTicks_TruncatesToWholeMicroseconds()
    {
        var clock = new DatabasePrecisionTimeProvider(new FakeTimeProvider(SubMicrosecond));

        var now = clock.GetUtcNow();

        now.ShouldBe(SubMicrosecond.AddTicks(-7));
        (now.Ticks % 10).ShouldBe(0);
        now.Offset.ShouldBe(TimeSpan.Zero);
    }

    [Fact]
    public void GetUtcNow_OnAWholeMicrosecond_IsUnchanged()
    {
        var wholeMicrosecond = SubMicrosecond.AddTicks(-7);

        new DatabasePrecisionTimeProvider(new FakeTimeProvider(wholeMicrosecond)).GetUtcNow().ShouldBe(wholeMicrosecond);
    }

    [IntegrationFact]
    public void Host_ResolvesTheDatabasePrecisionClock()
    {
        factory.Services.GetRequiredService<TimeProvider>().ShouldBeOfType<DatabasePrecisionTimeProvider>();
    }
}
