using System.Text.Json;
using CareBridge.BuildingBlocks.Testing.Containers;

namespace BuildingBlocks.Testing.Tests.Containers;

public sealed class ServiceBusEmulatorConfigTests
{
    [Fact]
    public void ToJson_QueueAndTopic_RendersEmulatorNamespace()
    {
        var config = new ServiceBusEmulatorConfig()
            .WithQueue("commands")
            .WithTopic("case-opened", "monitoring", "test-tap")
            .WithMaxDeliveryCount(3);

        using var json = JsonDocument.Parse(config.ToJson());

        var ns = json.RootElement.GetProperty("UserConfig").GetProperty("Namespaces")[0];
        var queue = ns.GetProperty("Queues")[0];
        var topic = ns.GetProperty("Topics")[0];
        ns.ShouldSatisfyAllConditions(
            () => ns.GetProperty("Name").GetString().ShouldBe("sbemulatorns"),
            () => queue.GetProperty("Name").GetString().ShouldBe("commands"),
            () => queue.GetProperty("Properties").GetProperty("MaxDeliveryCount").GetInt32().ShouldBe(3),
            () => topic.GetProperty("Name").GetString().ShouldBe("case-opened"),
            () => topic.GetProperty("Subscriptions").EnumerateArray()
                .Select(s => s.GetProperty("Name").GetString()).ShouldBe(["monitoring", "test-tap"]),
            () => topic.GetProperty("Subscriptions")[0].GetProperty("Properties").GetProperty("MaxDeliveryCount").GetInt32().ShouldBe(3),
            () => json.RootElement.GetProperty("UserConfig").GetProperty("Logging").GetProperty("Type").GetString().ShouldBe("File"));
    }

    [Fact]
    public Task ToJson_DefaultFixtureTopology_MatchesSnapshot()
    {
        var config = new ServiceBusEmulatorConfig()
            .WithQueue(ServiceBusEmulatorFixture.DefaultQueue)
            .WithTopic(ServiceBusEmulatorFixture.DefaultTopic, ServiceBusEmulatorFixture.DefaultSubscription);

        var json = config.ToJson();

        return VerifyJson(json);
    }

    [Fact]
    public void WithMaxDeliveryCount_Zero_Throws()
    {
        var config = new ServiceBusEmulatorConfig();

        Should.Throw<ArgumentOutOfRangeException>(() => config.WithMaxDeliveryCount(0));
    }
}
