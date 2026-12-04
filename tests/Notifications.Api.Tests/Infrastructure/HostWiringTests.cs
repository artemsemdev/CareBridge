using System.Diagnostics.Metrics;
using System.Net;
using CareBridge.BuildingBlocks.Testing.Categories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Notifications.Api.Infrastructure.Persistence;
using Notifications.Api.Infrastructure.Telemetry;
using Notifications.Domain.Delivery;

namespace Notifications.Api.Tests.Infrastructure;

/// <summary>
/// The platform wiring of the host: ServiceDefaults' health endpoints, the DbContext with the CareBridge conventions and
/// migrations that match the model, and the context's meter.
/// </summary>
[Collection(NotificationsApiTestGroup.Name)]
public sealed class HostWiringTests(NotificationsApiFactory factory)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationTheory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task HealthEndpoint_WithDatabaseUp_ReturnsHealthy(string path)
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(path, CancellationToken);

        // /health/ready includes the DbContext check (AddCareBridgeDbContext) and the dead-letter check (messaging).
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(CancellationToken)).ShouldBe("Healthy");
    }

    [Fact]
    public void Migrations_MatchTheModel()
    {
        // A model change without a migration fails here, without Docker. Add one with
        // dotnet ef migrations add <Name> --project src/Contexts/Notifications/Notifications.Api --output-dir Infrastructure/Persistence/Migrations
        using var db = new NotificationsDesignTimeDbContextFactory().CreateDbContext([]);

        db.Database.HasPendingModelChanges().ShouldBeFalse();
    }

    [Fact]
    public void Model_MapsNotificationsWithTheCareBridgeConventions()
    {
        using var db = new NotificationsDesignTimeDbContextFactory().CreateDbContext([]);

        var entity = db.Model.FindEntityType(typeof(Notification)).ShouldNotBeNull();
        entity.GetTableName().ShouldBe("notifications");
        entity.FindProperty(nameof(Notification.Channel)).ShouldNotBeNull().GetProviderClrType().ShouldBe(typeof(string));
        entity.FindProperty(nameof(Notification.CreatedAt)).ShouldNotBeNull().GetColumnName().ShouldBe("created_at");
        entity.FindProperty("UpdatedBy").ShouldNotBeNull();
        entity.GetProperties().ShouldContain(property => property.IsConcurrencyToken);
        entity.GetIndexes().Single(index => index.GetDatabaseName() == "ux_notifications_source_recipient_channel").IsUnique.ShouldBeTrue();
        entity.GetIndexes().Single(index => index.GetDatabaseName() == "ix_notifications_inbox").GetFilter().ShouldBe("channel = 'InApp'");
        entity.GetIndexes().Single(index => index.GetDatabaseName() == "ix_notifications_unread").GetFilter().ShouldBe("channel = 'InApp' AND read_at IS NULL");
    }

    [Fact]
    public void Metrics_FollowTheMetricConventions()
    {
        // CreateCareBridgeMeter and CreateCareBridgeCounter throw for a name or unit that breaks the conventions.
        using var services = new ServiceCollection().AddMetrics().BuildServiceProvider();

        var metrics = new NotificationsMetrics(services.GetRequiredService<IMeterFactory>());

        metrics.ShouldNotBeNull();
    }
}
