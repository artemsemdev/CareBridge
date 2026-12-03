using System.Net;
using System.Net.Http.Json;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareManagement.Integration.Tests.Infrastructure;

namespace CareManagement.Integration.Tests.Messaging;

/// <summary>
/// The API with its messaging wired to the real Service Bus emulator, before the context has any integration event
/// (#65): the Wolverine host starts, the dead-letter health check reaches the broker, and intake commits through the
/// outbox's unit of work without leaving an envelope behind.
/// </summary>
[Collection(CareManagementIntegrationTestGroup.Name)]
public sealed class MessagingWiringTests(CareManagementIntegrationFixture fixture)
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
    public async Task OpenCase_ThroughTheOutboxUnitOfWork_CommitsAndLeavesNoEnvelope()
    {
        using var client = fixture.CreateClient(Personas.Cora);

        using var response = await client.PostAsJsonAsync(
            "/api/v1/cases",
            new { patientRef = "PT-700001", primaryDiagnosis = "I50.9", dischargeDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1) },
            CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await CareManagementIntegrationFixture.ScalarAsync(fixture.Database,
            "select count(*) from cases where patient_ref = 'PT-700001' and status = 'Active'"))
            .ShouldBe(1);
        (await CareManagementIntegrationFixture.ScalarAsync(fixture.Database,
            "select count(*) from wolverine.wolverine_outgoing_envelopes"))
            .ShouldBe(0, "the context publishes no integration event yet");
    }
}
