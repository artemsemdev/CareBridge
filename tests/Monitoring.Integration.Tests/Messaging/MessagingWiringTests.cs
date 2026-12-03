using System.Net;
using System.Net.Http.Json;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Waiting;
using Monitoring.Integration.Tests.Infrastructure;

namespace Monitoring.Integration.Tests.Messaging;

/// <summary>
/// The API with its messaging wired to the real Service Bus emulator: the Wolverine host starts with its topic, the
/// dead-letter health check reaches the broker, and a batch commits through the outbox's unit of work, whose envelopes
/// are sent and leave the outbox empty.
/// </summary>
[Collection(MonitoringIntegrationTestGroup.Name)]
public sealed class MessagingWiringTests(MonitoringIntegrationFixture fixture)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task ReadinessProbe_WithTheEmulator_ReturnsHealthy()
    {
        using var client = fixture.CreateClient();

        using var response = await client.GetAsync("/health/ready", CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(CancellationToken)).ShouldBe("Healthy");
    }

    [IntegrationFact]
    public async Task Batch_ThroughTheOutboxUnitOfWork_CommitsAndDrainsTheOutbox()
    {
        using var client = fixture.CreateClient(Personas.DrLee);
        var caseId = Guid.CreateVersion7();
        var taken = DateTimeOffset.UtcNow.AddMinutes(-5);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/observations:batch")
        {
            Content = JsonContent.Create(new
            {
                items = new object[]
                {
                    new { caseId, code = "8480-6", value = 142m, unit = "mm[Hg]", effectiveAt = taken, source = "device" },
                    new { caseId, code = "8462-4", value = 91m, unit = "mm[Hg]", effectiveAt = taken, source = "device" },
                },
            }),
        };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("N"));

        using var response = await client.SendAsync(request, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        (await MonitoringIntegrationFixture.ScalarAsync(fixture.Database, $"select count(*) from observations where case_id = '{caseId}'"))
            .ShouldBe(2);
        await Eventually.UntilAsync(
            async _ => await MonitoringIntegrationFixture.ScalarAsync(fixture.Database, "select count(*) from wolverine.wolverine_outgoing_envelopes") == 0,
            TimeSpan.FromSeconds(30),
            "the outbox is drained once the broker has the events",
            cancellationToken: CancellationToken);
    }
}
