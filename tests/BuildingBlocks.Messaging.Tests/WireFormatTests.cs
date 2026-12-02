using System.Text.Json;
using BuildingBlocks.Messaging.Tests.Infrastructure;
using CareBridge.BuildingBlocks.Contracts;
using CareBridge.BuildingBlocks.Messaging.Outbox;
using CareBridge.BuildingBlocks.Testing.Categories;
using Messaging.Sample.Contracts;

namespace BuildingBlocks.Messaging.Tests;

/// <summary>
/// What a published event looks like on Service Bus: the versioned type alias instead of a CLR name (ADR-016 risk 7),
/// the CloudEvents attributes as application properties, and the body in the contract wire format.
/// </summary>
[Collection(MessagingTestGroup.Name)]
public sealed class WireFormatTests(MessagingFixture fixture, ITestOutputHelper output)
{
    [IntegrationFact]
    public async Task PublishedEvent_CarriesTheVersionedAlias_CloudEventsProperties_AndTheContractBody()
    {
        var intake = await fixture.RegisterAsync(Reference.New("wire"));

        var message = await fixture.ReadTapAsync(MessagingFixture.IntakeRegisteredTopic, intake.Id, TimeSpan.FromSeconds(30));
        foreach (var (key, value) in message.ApplicationProperties.OrderBy(property => property.Key, StringComparer.Ordinal))
        {
            output.WriteLine($"{key} = {value}");
        }

        output.WriteLine($"MessageId = {message.MessageId}; Subject = {message.Subject}; CorrelationId = {message.CorrelationId}; ContentType = {message.ContentType}; Body = {message.Body}");

        var descriptor = IntegrationEventDescriptor.For<IntakeRegistered>();
        // Wolverine's Service Bus mapper carries the message type in the broker's Subject.
        message.Subject.ShouldBe("carebridge.sample-producer.intake-registered.v1");
        message.ApplicationProperties.Values.Select(value => value?.ToString() ?? string.Empty).Append(message.Subject)
            .ShouldNotContain(value => value.Contains(typeof(IntakeRegistered).FullName!, StringComparison.Ordinal));
        message.ApplicationProperties[CloudEventProperties.SpecVersion].ShouldBe("1.0");
        message.ApplicationProperties[CloudEventProperties.Type].ShouldBe(descriptor.Type);
        message.ApplicationProperties[CloudEventProperties.Source].ShouldBe(descriptor.Source);
        message.ApplicationProperties[CloudEventProperties.DataVersion].ShouldBe("1");
        DateTimeOffset.Parse((string)message.ApplicationProperties[CloudEventProperties.Time], System.Globalization.CultureInfo.InvariantCulture)
            .ShouldBeGreaterThanOrEqualTo(intake.RegisteredAt);
        Guid.TryParse(message.MessageId, out _).ShouldBeTrue();

        var body = JsonSerializer.Deserialize<IntakeRegistered>(message.Body.ToString(), IntegrationEventJson.Options).ShouldNotBeNull();
        body.ShouldBe(new IntakeRegistered(intake.Id, intake.ReferenceCode, intake.RegisteredAt));
        message.Body.ToString().ShouldContain("\"intakeId\"");
    }
}
