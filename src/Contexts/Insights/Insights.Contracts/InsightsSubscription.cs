namespace Insights.Contracts;

/// <summary>
/// How insights takes part in messaging. Insights is the read side (#86): it publishes no integration event, and it reads
/// every event the other contexts publish through a subscription of its own on each topic. The AppHost declares that
/// subscription on every topic, and <c>Insights.Api</c> listens on it.
/// </summary>
public static class InsightsSubscription
{
    /// <summary>The Service Bus subscription insights reads on every topic, and its Wolverine service name.</summary>
    public const string Name = "insights";
}
