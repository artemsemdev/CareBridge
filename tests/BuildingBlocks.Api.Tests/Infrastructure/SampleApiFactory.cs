using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace BuildingBlocks.Api.Tests.Infrastructure;

/// <summary>
/// Hosts tests/BuildingBlocks.Api.SampleApi in memory. Data Protection uses an ephemeral key ring so tests do not
/// write keys to the developer's profile.
/// </summary>
public sealed class SampleApiFactory : WebApplicationFactory<Program>
{
    /// <summary>Gets the host environment. Defaults to Development, like <see cref="WebApplicationFactory{TEntryPoint}"/>.</summary>
    public string EnvironmentName { get; init; } = Environments.Development;

    /// <summary>Gets an optional base64 HMAC key for cursors; when unset, cursors use Data Protection.</summary>
    public string? CursorSigningKey { get; init; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(EnvironmentName);

        if (CursorSigningKey is not null)
        {
            builder.UseSetting("CareBridge:Api:Pagination:CursorSigningKey", CursorSigningKey);
        }

        builder.ConfigureTestServices(services => services.AddDataProtection().UseEphemeralDataProtectionProvider());
    }
}
