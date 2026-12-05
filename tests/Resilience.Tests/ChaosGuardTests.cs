using System.Net;
using CareBridge.ServiceDefaults;
using CareBridge.ServiceDefaults.Chaos;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Resilience.Tests;

/// <summary>
/// The chaos strategies of the service defaults (#92): off unless configured, refused outside the test environments,
/// and, when on, injected into every outgoing HTTP call of a service.
/// </summary>
public sealed class ChaosGuardTests
{
    [Fact]
    public void Chaos_IsOff_ByDefault_InEveryEnvironment()
    {
        foreach (var environment in new[] { Environments.Production, Environments.Staging, Environments.Development, CareBridgeChaosOptions.TestingEnvironment })
        {
            CareBridgeChaos.IsActive(Configuration(), new Environment(environment)).ShouldBeFalse(environment);
        }
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    [InlineData("production-eu")]
    public void Chaos_EnabledOutsideTheTestEnvironments_StopsTheService(string environment)
    {
        var exception = Should.Throw<InvalidOperationException>(
            () => CareBridgeChaos.IsActive(Configuration(("Chaos:Enabled", "true")), new Environment(environment)));

        exception.Message.ShouldContain(environment);
    }

    [Theory]
    [InlineData("Chaos:LatencyInjectionRate", "1.5")]
    [InlineData("Chaos:FaultInjectionRate", "-0.1")]
    [InlineData("Chaos:OutcomeStatusCode", "42")]
    [InlineData("Chaos:Latency", "-00:00:01")]
    public void Chaos_WithAnInvalidSetting_IsRefused(string key, string value) =>
        Should.Throw<InvalidOperationException>(
            () => CareBridgeChaos.IsActive(Configuration(("Chaos:Enabled", "true"), (key, value)), new Environment(CareBridgeChaosOptions.TestingEnvironment)));

    [Fact]
    public async Task Chaos_InATestEnvironment_InjectsTheConfiguredOutcome_IntoEveryHttpClient()
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            EnvironmentName = CareBridgeChaosOptions.TestingEnvironment,
            DisableDefaults = true,
        });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Chaos:Enabled"] = "true",
            ["Chaos:OutcomeInjectionRate"] = "1",
            ["Chaos:OutcomeStatusCode"] = "418",
        });
        builder.AddServiceDefaults();
        using var host = builder.Build();
        using var client = host.Services.GetRequiredService<IHttpClientFactory>().CreateClient("downstream");

        // Port 9 (discard) on loopback: nothing answers there; the response can only come from the chaos strategy.
        using var response = await client.GetAsync(new Uri("http://127.0.0.1:9/"), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe((HttpStatusCode)418);
    }

    private static IConfiguration Configuration(params (string Key, string Value)[] settings) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(settings.Select(setting => KeyValuePair.Create(setting.Key, (string?)setting.Value)))
            .Build();

    private sealed class Environment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;

        public string ApplicationName { get; set; } = "resilience-tests";

        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = new Microsoft.Extensions.FileProviders.NullFileProvider();
    }
}
