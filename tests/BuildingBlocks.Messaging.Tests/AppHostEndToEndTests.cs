using System.Net;
using System.Net.Http.Json;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.DistributedApplications;
using CareBridge.BuildingBlocks.Testing.Waiting;
using Messaging.Sample.Consumer;
using Messaging.Sample.Contracts;
using Messaging.Sample.Producer;

namespace BuildingBlocks.Messaging.Tests;

/// <summary>
/// Starts tests/Messaging.Sample/Messaging.Sample.AppHost: PostgreSQL, the Service Bus emulator with the topology from
/// the CareBridge.Hosting helpers, and per context a migrator (EF Core migrations and the Wolverine message store) and
/// an API. An intake registered on the producer reaches the consumer through the real topology.
/// </summary>
public sealed class AppHostEndToEndTests(MessagingSampleApp app, ITestOutputHelper output) : IClassFixture<MessagingSampleApp>
{
    [IntegrationFact]
    public async Task IntakeRegisteredOnTheProducer_IsHandledByTheConsumer()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var producer = app.CreateHttpClient(SampleContexts.Producer, "http");
        using var consumer = app.CreateHttpClient(SampleContexts.Consumer, "http");

        using var response = await producer.PostAsJsonAsync("/intakes", new RegisterIntake($"apphost-{Guid.NewGuid():N}"), cancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var intake = (await response.Content.ReadFromJsonAsync<IntakeResponse>(cancellationToken)).ShouldNotBeNull();

        var handled = await Eventually.ReturnsAsync(
            ct => consumer.GetFromJsonAsync<List<HandledEvent>>($"/handled/{intake.Id}", ct)!,
            events => events is { Count: > 0 },
            TimeSpan.FromSeconds(60),
            "the consumer handles the event",
            TimeSpan.FromMilliseconds(500),
            cancellationToken);

        handled.ShouldNotBeNull().Count.ShouldBe(1);
        handled[0].MessageType.ShouldBe("carebridge.sample-producer.intake-registered.v1");
        output.WriteLine($"AppHost: intake {intake.Id} registered on {SampleContexts.Producer}, handled by {SampleContexts.Consumer} as message {handled[0].MessageId}.");
    }
}

/// <summary>The sample AppHost, started once for <see cref="AppHostEndToEndTests"/>.</summary>
public sealed class MessagingSampleApp : AspireAppFixture<Projects.Messaging_Sample_AppHost>
{
    /// <inheritdoc />
    protected override IEnumerable<string> ResourcesToWaitFor => [SampleContexts.Producer, SampleContexts.Consumer];
}
