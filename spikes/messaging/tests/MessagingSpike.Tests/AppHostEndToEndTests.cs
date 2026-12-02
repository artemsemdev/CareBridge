using System.Net.Http.Json;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using MessagingSpike.Consumer;
using MessagingSpike.Intake;

namespace MessagingSpike.Tests;

/// <summary>
/// Smoke test of the real topology: the Aspire AppHost starts PostgreSQL, the Service Bus emulator
/// (topics/subscriptions rendered from the AppHost model) and both services; an intake POSTed to the
/// intake service is handled by the consumer service.
/// </summary>
public sealed class AppHostEndToEndTests(ITestOutputHelper output)
{
    [Fact]
    public async Task AppHost_RegisterIntake_ConsumerHandlesEvent()
    {
        var ct = TestContext.Current.CancellationToken;
        var appHost = await DistributedApplicationTestingBuilder.CreateAsync<Projects.MessagingSpike_AppHost>(ct);
        output.WriteLine("Resources: " + string.Join(", ", appHost.Resources.Select(r => r.Name)));

        await using var app = await appHost.BuildAsync(ct);
        using var startup = CancellationTokenSource.CreateLinkedTokenSource(ct);
        startup.CancelAfter(TimeSpan.FromMinutes(5));
        await app.StartAsync(startup.Token);
        await app.ResourceNotifications.WaitForResourceHealthyAsync("intake", startup.Token);
        await app.ResourceNotifications.WaitForResourceHealthyAsync("consumer", startup.Token);

        using var intakeClient = app.CreateHttpClient("intake");
        using var consumerClient = app.CreateHttpClient("consumer");

        var response = await intakeClient.PostAsJsonAsync("/intakes", new RegisterIntake($"e2e-{Guid.NewGuid():N}"[..24], null), ct);
        response.EnsureSuccessStatusCode();
        var intake = (await response.Content.ReadFromJsonAsync<IntakeResponse>(ct))!;

        var handled = await MessagingFixture.EventuallyAsync(
            async () => await consumerClient.GetFromJsonAsync<List<HandledEvent>>($"/handled/{intake.Id}", ct) ?? [],
            h => h.Count > 0, TimeSpan.FromSeconds(60));

        handled.Count.ShouldBe(1);
        output.WriteLine($"AppHost end-to-end: intake {intake.Id} -> Service Bus emulator -> consumer (message {handled[0].MessageId}).");
    }
}
