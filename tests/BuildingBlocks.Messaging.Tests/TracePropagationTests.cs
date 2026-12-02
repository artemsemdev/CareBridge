using System.Diagnostics;
using BuildingBlocks.Messaging.Tests.Infrastructure;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Waiting;

namespace BuildingBlocks.Messaging.Tests;

/// <summary>The W3C trace context flows from the HTTP request through the outbox and the broker into the handler.</summary>
[Collection(MessagingTestGroup.Name)]
public sealed class TracePropagationTests(MessagingFixture fixture, ITestOutputHelper output)
{
    private const string SourceName = "BuildingBlocks.Messaging.Tests";

    private static readonly ActivitySource Source = new(SourceName);

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task Handler_RunsInTheTraceOfTheRequestThatPublished()
    {
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == SourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
        };
        ActivitySource.AddActivityListener(listener);

        Guid intakeId;
        ActivityTraceId traceId;
        using (var activity = Source.StartActivity("register intake").ShouldNotBeNull())
        {
            traceId = activity.TraceId;
            intakeId = (await fixture.RegisterAsync(Reference.New("trace"))).Id;
        }

        var handled = await Eventually.ReturnsAsync(ct => fixture.HandledAsync(intakeId, ct), h => h.Count > 0, TimeSpan.FromSeconds(30), "the event is handled", cancellationToken: CancellationToken);

        handled[0].TraceId.ShouldBe(traceId.ToHexString());
        output.WriteLine($"Test trace {traceId}: the consumer's handler ran in the same trace.");

        // On the wire: Wolverine carries the W3C trace context of the producer's span in an application property.
        var message = await fixture.ReadTapAsync(MessagingFixture.IntakeRegisteredTopic, intakeId, TimeSpan.FromSeconds(30));
        var carrier = message.ApplicationProperties.SingleOrDefault(property => property.Value?.ToString()?.Contains(traceId.ToHexString(), StringComparison.Ordinal) == true);
        output.WriteLine($"Trace context on the wire: {carrier.Key}={carrier.Value}");
        carrier.Key.ShouldNotBeNull();
        carrier.Value.ShouldNotBeNull().ToString().ShouldNotBeNull().ShouldMatch("^00-[0-9a-f]{32}-[0-9a-f]{16}-[0-9a-f]{2}$");
    }
}
