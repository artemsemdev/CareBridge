using System.Net;
using CareBridge.BuildingBlocks.Testing.Categories;
using Coordination.Integration.Tests.Infrastructure;

namespace Coordination.Integration.Tests.Messaging;

/// <summary>
/// The API with its messaging wired to the real Service Bus emulator: the Wolverine host starts with its topics and its
/// subscription on <c>alert-raised</c>, and the dead-letter health check reaches the broker.
/// </summary>
[Collection(CoordinationIntegrationTestGroup.Name)]
public sealed class MessagingWiringTests(CoordinationIntegrationFixture fixture)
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
}
