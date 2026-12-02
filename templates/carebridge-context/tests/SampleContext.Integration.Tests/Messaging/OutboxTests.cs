using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CareBridge.BuildingBlocks.Contracts;
using CareBridge.BuildingBlocks.Messaging.Outbox;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Waiting;
using SampleContext.Api.Features.OpenExampleItem;
using SampleContext.Contracts;
using SampleContext.Integration.Tests.Infrastructure;

namespace SampleContext.Integration.Tests.Messaging;

/// <summary>
/// The transactional outbox end to end: opening an example item commits the row and <see cref="ExampleItemOpened"/>
/// together, and the outbox relays the event to Service Bus under its versioned name.
/// </summary>
[Collection(SampleContextIntegrationTestGroup.Name)]
public sealed class OutboxTests(SampleContextIntegrationFixture fixture, ITestOutputHelper output)
{
    private const string Outbox = "select count(*) from wolverine.wolverine_outgoing_envelopes";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task OpenExampleItem_PublishesExampleItemOpened_AndDrainsTheOutbox()
    {
        using var client = fixture.CreateClient(Personas.Cora);
        using var response = await client.PostAsJsonAsync("/api/v1/example-items", new { title = "Outbox check" }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var item = (await response.Content.ReadFromJsonAsync<OpenExampleItemResponse>(CancellationToken)).ShouldNotBeNull();

        var message = await fixture.ReadTapAsync(SampleContextIntegrationFixture.ExampleItemOpenedTopic, item.Id, Timeout);

        // Wolverine's Service Bus mapper carries the message type, carebridge.<context>.<event>.v<version>, in Subject.
        message.Subject.ShouldBe("carebridge.sample-context.example-item-opened.v1");
        message.ApplicationProperties[CloudEventProperties.DataVersion].ShouldBe("1");
        var body = JsonSerializer.Deserialize<ExampleItemOpened>(message.Body.ToString(), IntegrationEventJson.Options).ShouldNotBeNull();
        body.ExampleItemId.ShouldBe(item.Id);
        body.OpenedAt.ShouldBe(item.OpenedAt, TimeSpan.FromMilliseconds(1)); // PostgreSQL stores microseconds
        await Eventually.UntilAsync(
            async _ => await SampleContextIntegrationFixture.ScalarAsync(fixture.Database, Outbox) == 0,
            Timeout,
            "the outbox drains",
            cancellationToken: CancellationToken);
        output.WriteLine($"Example item {item.Id}: {message.Subject} delivered as message {message.MessageId}; outbox drained.");
    }
}
