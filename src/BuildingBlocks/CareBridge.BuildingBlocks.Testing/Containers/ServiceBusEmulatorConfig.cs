using System.Text.Json;

namespace CareBridge.BuildingBlocks.Testing.Containers;

/// <summary>
/// Builds the Azure Service Bus emulator's <c>Config.json</c> in code. The emulator cannot create queues, topics or
/// subscriptions at run time from a data-plane client, so the topology a test needs is declared up front
/// (ADR-016, spike finding).
/// </summary>
/// <example>
/// <code>
/// var config = new ServiceBusEmulatorConfig()
///     .WithQueue("commands")
///     .WithTopic("case-opened", "monitoring", "test-tap");
/// </code>
/// </example>
public sealed class ServiceBusEmulatorConfig
{
    /// <summary>The only namespace name the emulator accepts.</summary>
    public const string NamespaceName = "sbemulatorns";

    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

    private readonly List<string> _queues = [];
    private readonly List<(string Topic, string[] Subscriptions)> _topics = [];

    /// <summary>Gets the maximum delivery count of every queue and subscription. The default is 10.</summary>
    public int MaxDeliveryCount { get; private set; } = 10;

    /// <summary>Gets the declared queue names.</summary>
    public IReadOnlyList<string> Queues => _queues;

    /// <summary>Gets the declared topics and their subscriptions.</summary>
    public IReadOnlyList<(string Topic, string[] Subscriptions)> Topics => _topics;

    /// <summary>Adds a queue.</summary>
    /// <param name="name">The queue name.</param>
    /// <returns>This configuration.</returns>
    public ServiceBusEmulatorConfig WithQueue(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        _queues.Add(name);
        return this;
    }

    /// <summary>Adds a topic with its subscriptions (each without filter rules).</summary>
    /// <param name="name">The topic name.</param>
    /// <param name="subscriptions">The subscription names.</param>
    /// <returns>This configuration.</returns>
    public ServiceBusEmulatorConfig WithTopic(string name, params string[] subscriptions)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        _topics.Add((name, subscriptions));
        return this;
    }

    /// <summary>Sets the maximum delivery count of every queue and subscription.</summary>
    /// <param name="count">The number of delivery attempts before a message is dead-lettered.</param>
    /// <returns>This configuration.</returns>
    public ServiceBusEmulatorConfig WithMaxDeliveryCount(int count)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        MaxDeliveryCount = count;
        return this;
    }

    /// <summary>Renders the emulator configuration as JSON.</summary>
    /// <returns>The content of <c>Config.json</c>.</returns>
    public string ToJson()
    {
        var document = new
        {
            UserConfig = new
            {
                Namespaces = new[]
                {
                    new
                    {
                        Name = NamespaceName,
                        Queues = _queues.Select(queue => new { Name = queue, Properties = EntityProperties() }).ToArray(),
                        Topics = _topics.Select(topic => new
                        {
                            Name = topic.Topic,
                            Properties = new
                            {
                                DefaultMessageTimeToLive = "PT1H",
                                DuplicateDetectionHistoryTimeWindow = "PT20S",
                                RequiresDuplicateDetection = false,
                            },
                            Subscriptions = topic.Subscriptions.Select(subscription => new
                            {
                                Name = subscription,
                                Properties = SubscriptionProperties(),
                                Rules = Array.Empty<object>(),
                            }).ToArray(),
                        }).ToArray(),
                    },
                },
                Logging = new { Type = "File" },
            },
        };

        return JsonSerializer.Serialize(document, WriteOptions);
    }

    /// <summary>Writes the configuration to a new temporary file.</summary>
    /// <returns>The path of the file. The caller deletes it.</returns>
    public string WriteToTempFile()
    {
        var path = Path.Combine(Path.GetTempPath(), $"carebridge-servicebus-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, ToJson());
        return path;
    }

    private object EntityProperties() => new
    {
        DeadLetteringOnMessageExpiration = false,
        DefaultMessageTimeToLive = "PT1H",
        DuplicateDetectionHistoryTimeWindow = "PT20S",
        ForwardDeadLetteredMessagesTo = string.Empty,
        ForwardTo = string.Empty,
        LockDuration = "PT1M",
        MaxDeliveryCount,
        RequiresDuplicateDetection = false,
        RequiresSession = false,
    };

    private object SubscriptionProperties() => new
    {
        DeadLetteringOnMessageExpiration = false,
        DefaultMessageTimeToLive = "PT1H",
        LockDuration = "PT1M",
        MaxDeliveryCount,
        ForwardDeadLetteredMessagesTo = string.Empty,
        ForwardTo = string.Empty,
        RequiresSession = false,
    };
}
