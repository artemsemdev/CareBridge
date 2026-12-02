using System.Text.RegularExpressions;

namespace MessagingSpike.Messaging;

/// <summary>
/// Topology convention: one Service Bus <b>topic per integration event type</b> (kebab-case of the
/// type name) and one <b>subscription per consuming bounded context</b> (the context name).
/// The same names are declared in the Aspire AppHost / emulator config and, later, in Bicep.
/// </summary>
public static partial class Topology
{
    public static string TopicFor<TEvent>() => TopicFor(typeof(TEvent));

    public static string TopicFor(Type eventType) => KebabCase().Replace(eventType.Name, "-$1").ToLowerInvariant();

    public static string SubscriptionFor(string consumingContext) => consumingContext.ToLowerInvariant();

    [GeneratedRegex("(?<!^)([A-Z])")]
    private static partial Regex KebabCase();
}
