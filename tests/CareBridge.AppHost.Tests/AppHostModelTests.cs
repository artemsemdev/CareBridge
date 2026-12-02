using Aspire.Hosting.JavaScript;

namespace CareBridge.AppHost.Tests;

/// <summary>
/// Checks how the AppHost wires the v2 SPA (#51) from its application model, without starting anything: no Docker,
/// Node.js or pnpm needed. The smoke test leaves the SPAs out because they need a package install.
/// </summary>
public sealed class AppHostModelTests
{
    [Fact]
    public async Task Web_IsAViteApp_InSrcFrontend_InstalledWithPnpmFromTheLockfile()
    {
        await using var appHost = await DistributedApplicationTestingBuilder.CreateAsync<Projects.CareBridge_AppHost>(
            TestContext.Current.CancellationToken);

        var web = Assert.IsType<ViteAppResource>(Assert.Single(appHost.Resources, resource => resource.Name == "web"));

        var frontend = Path.GetFullPath(Path.Combine(appHost.AppHostDirectory, "..", "..", "Frontend"));
        Assert.Equal(frontend, Path.GetFullPath(web.WorkingDirectory));
        Assert.True(File.Exists(Path.Combine(frontend, "pnpm-lock.yaml")), $"{frontend} should contain pnpm-lock.yaml.");

        // AddViteApp adds npm as the default package manager; Aspire uses the last annotation, the one WithPnpm adds.
        Assert.True(web.TryGetLastAnnotation<JavaScriptPackageManagerAnnotation>(out var packageManager));
        Assert.Equal("pnpm", packageManager.ExecutableName);

        Assert.True(web.TryGetLastAnnotation<JavaScriptInstallCommandAnnotation>(out var install));
        Assert.Contains("--frozen-lockfile", install.Args);

        Assert.Single(appHost.Resources.OfType<JavaScriptInstallerResource>(), resource => resource.Name == "web-installer");
    }

    [Fact]
    public async Task Web_IsLeftOut_WhenIncludeWebIsFalse()
    {
        await using var appHost = await DistributedApplicationTestingBuilder.CreateAsync<Projects.CareBridge_AppHost>(
            ["--AppHost:IncludeWeb=false"],
            TestContext.Current.CancellationToken);

        Assert.DoesNotContain(appHost.Resources, resource => resource.Name is "web" or "web-installer");
    }
}
