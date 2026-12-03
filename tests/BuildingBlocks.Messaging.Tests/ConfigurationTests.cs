using CareBridge.BuildingBlocks.Messaging;
using CareBridge.BuildingBlocks.Messaging.Storage;
using Messaging.Sample.Consumer;
using Messaging.Sample.Contracts;
using Messaging.Sample.Producer;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Configuration;
using Wolverine.Util;

namespace BuildingBlocks.Messaging.Tests;

/// <summary>Options, model mapping and registration checks that need no Docker.</summary>
public sealed class ConfigurationTests
{
    [Fact]
    public void Options_Defaults_RetryTwiceThenDeadLetter()
    {
        var options = Read([]);

        options.RetryDelays.ShouldBe([TimeSpan.FromMilliseconds(200), TimeSpan.FromSeconds(1)]);
        options.MaxAttempts.ShouldBe(3);
        options.Schema.ShouldBe("wolverine");
        options.BrokerConnectionName.ShouldBe("messaging");
    }

    [Fact]
    public void Options_ConfiguredRetryDelays_ReplaceTheDefaults()
    {
        var options = Read(new()
        {
            ["Messaging:RetryDelays:0"] = "00:00:01",
            ["Messaging:RetryDelays:1"] = "00:00:05",
            ["Messaging:RetryDelays:2"] = "00:00:30",
        });

        options.RetryDelays.ShouldBe([TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30)]);
        options.MaxAttempts.ShouldBe(4);
    }

    [Fact]
    public void Options_NonPositiveRetryDelay_IsRejected() =>
        Should.Throw<InvalidOperationException>(() => Read(new() { ["Messaging:RetryDelays:0"] = "00:00:00" }));

    [Theory]
    [InlineData(typeof(ProducerDbContext))]
    [InlineData(typeof(ConsumerDbContext))]
    public void MessageStorage_IsMappedButLeftOutOfMigrationsAndConventions(Type contextType)
    {
        using var context = CreateContext(contextType);
        var storage = context.GetService<IDesignTimeModel>().Model.GetEntityTypes().Where(MessageStorageModelBuilderExtensions.IsMessageStorage).ToList();

        storage.Select(entity => entity.GetTableName()).ShouldBe(["wolverine_incoming_envelopes", "wolverine_outgoing_envelopes"], ignoreOrder: true);
        storage.ShouldAllBe(entity => entity.GetSchema() == "wolverine");
        storage.ShouldAllBe(entity => entity.IsTableExcludedFromMigrations());

        // No audit columns or concurrency token from the CareBridge conventions on Wolverine's tables.
        storage.SelectMany(entity => entity.GetProperties())
            .ShouldNotContain(property => property.GetColumnName() == "created_at" || property.GetColumnName() == "xmin");
    }

    [Theory]
    [InlineData(typeof(ProducerDbContext))]
    [InlineData(typeof(ConsumerDbContext))]
    public void Migrations_AreUpToDateWithTheModel(Type contextType)
    {
        using var context = CreateContext(contextType);

        context.Database.HasPendingModelChanges().ShouldBeFalse();
    }

    [Fact]
    public void Builder_RejectsAnEventWithoutAContractIdentity()
    {
        var builder = new CareBridgeMessagingBuilder("sample-producer", typeof(ProducerDbContext).Assembly);

        Should.Throw<InvalidOperationException>(() => builder.Publish<EventWithoutIdentity>());
    }

    [Fact]
    public void MessageNaming_UsesTheVersionedAliasForIntegrationEventsOnly()
    {
        var naming = new IntegrationEventMessageNaming();

        naming.TryDetermineName(typeof(IntakeRegistered), out var alias).ShouldBeTrue();
        alias.ShouldBe("carebridge.sample-producer.intake-registered.v1");
        naming.TryDetermineName(typeof(EventWithoutIdentity), out _).ShouldBeFalse();
        naming.TryDetermineName(typeof(string), out _).ShouldBeFalse();
    }

    [Fact]
    public void MessageNaming_RegistersOnceWhenHostsConfigureConcurrently()
    {
        // Parallel test classes configure hosts at the same time; WolverineMessageNaming's static strategy list is not
        // safe for concurrent writes, so the registration must happen once (a corrupted list fails lookups with an NRE).
        Parallel.For(0, 64, _ => IntegrationEventMessageNaming.EnsureRegistered());

        typeof(IntakeRegistered).ToMessageTypeName().ShouldBe("carebridge.sample-producer.intake-registered.v1");
        typeof(EventWithoutIdentity).ToMessageTypeName().ShouldNotBeNullOrWhiteSpace();
    }

    private static CareBridgeMessagingOptions Read(Dictionary<string, string?> settings) =>
        CareBridgeMessagingExtensions.ReadOptions(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());

    private static DbContext CreateContext(Type contextType) =>
        contextType == typeof(ProducerDbContext)
            ? new ProducerDesignTimeDbContextFactory().CreateDbContext([])
            : new ConsumerDesignTimeDbContextFactory().CreateDbContext([]);

    /// <summary>An event type without <c>[IntegrationEvent]</c>.</summary>
    private sealed record EventWithoutIdentity : CareBridge.BuildingBlocks.Contracts.IIntegrationEvent;
}
