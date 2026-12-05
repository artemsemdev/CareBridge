using Azure.Core;
using CareBridge.Bff.AccessAudit;
using CareBridge.Bff.Authentication;
using CareBridge.Bff.Configuration;
using CareBridge.Bff.Demo;
using CareBridge.Bff.Endpoints;
using CareBridge.Bff.Live;
using CareBridge.Bff.Persistence;
using CareBridge.Bff.Proxy;
using CareBridge.Bff.Security;
using CareBridge.Bff.Sessions;
using CareBridge.Bff.Spa;
using CareBridge.Bff.Tokens;
using CareBridge.BuildingBlocks.Data;
using CareBridge.ServiceDefaults.Chaos;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Yarp.ReverseProxy.Configuration;
using Yarp.ReverseProxy.Forwarder;

namespace CareBridge.Bff;

/// <summary>Composes the BFF: services in <see cref="AddCareBridgeBff"/>, pipeline in <see cref="UseCareBridgeBff"/>.</summary>
public static class BffHostingExtensions
{
    /// <summary>The Data Protection application name; it isolates the BFF's keys from any other app's.</summary>
    public const string DataProtectionApplicationName = "CareBridge.Bff";

    /// <summary>Registers the BFF's services.</summary>
    /// <param name="builder">The host builder.</param>
    /// <returns>The same builder.</returns>
    public static WebApplicationBuilder AddCareBridgeBff(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var services = builder.Services;

        services.AddOptions<BffOptions>()
            .BindConfiguration(BffOptions.SectionName)
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<BffOptions>, BffOptionsValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<BffOptions>, BffDemoSignInValidator>());

        // Kestrel's own cap, for bodies without Content-Length; RequestSizeLimitMiddleware answers with ProblemDetails.
        services.AddOptions<KestrelServerOptions>()
            .Configure<IOptions<BffOptions>>((kestrel, bff) =>
            {
                kestrel.AddServerHeader = false;
                kestrel.Limits.MaxRequestBodySize = bff.Value.MaxRequestBodySize;
            });

        // HSTS for a year, subdomains included (ASVS 5.0 3.4.1, #93); UseHsts adds it outside Development, and never for
        // loopback hosts.
        services.AddHsts(hsts =>
        {
            hsts.MaxAge = TimeSpan.FromDays(365);
            hsts.IncludeSubDomains = true;
        });

        services.TryAddSingleton(TimeProvider.System);
        services.AddMemoryCache();
        services.AddProblemDetails(options => options.CustomizeProblemDetails = BffProblems.Customize);

        // Sessions and Data Protection keys in the BFF's own PostgreSQL database (ADR-018 §1). In Azure the database
        // connection signs in with the BFF's managed identity (#60), and the key ring is wrapped with a Key Vault key, so
        // a copy of the database alone decrypts no session. The database key ring wins over the Container Apps platform
        // setting, which the AppHost turns off (docs/architecture/identity.md).
        BffConnectionPool.Cap(builder.Configuration, BffDbContext.ConnectionName);
        builder.AddCareBridgeDbContext<BffDbContext>(BffDbContext.ConnectionName);
        var dataProtection = services.AddDataProtection()
            .SetApplicationName(DataProtectionApplicationName)
            .PersistKeysToDbContext<BffDbContext>();
        var keyVaultKey = builder.Configuration.GetValue<Uri?>($"{BffOptions.SectionName}:{nameof(BffOptions.DataProtection)}:{nameof(BffDataProtectionOptions.KeyVaultKeyUri)}");
        if (keyVaultKey is not null)
        {
            dataProtection.ProtectKeysWithAzureKeyVault(keyVaultKey, provider => provider.GetRequiredService<TokenCredential>());
        }

        services.AddSingleton<ITicketStore, DatabaseTicketStore>();
        services.AddHostedService<ExpiredSessionCleaner>();

        services.AddBffAuthentication();
        services.AddSingleton<OidcTokenClient>();
        services.AddSingleton<AudienceTokenProvider>();
        services.AddSingleton<EndSessionHandles>();

        // The one-click demo sign-in (#100): its endpoints exist only with Bff:DemoSignIn:Enabled, which the validator
        // allows only in Development with Keycloak.
        services.AddSingleton<DemoLoginAgent>();

        // Deny by default: every endpoint needs a session unless it is explicitly anonymous (ADR-018 §3).
        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

        services.AddBffRateLimiting();

        // Live updates (#81): the SignalR hub and the Service Bus subscriptions that feed it.
        services.AddBffLiveUpdates();

        // Access auditing (#85): PatientRecordAccessed for case-scoped reads, published to Service Bus.
        services.AddBffAccessAudit();

        services.AddSingleton<IProxyConfigProvider, BffProxyConfigProvider>();
        services.AddReverseProxy()
            .AddTransformFactory<ContextLocationTransform>()
            .AddServiceDiscoveryDestinationResolver();

        // A timeout and a circuit breaker per context (#92); with chaos on (resilience tests only), the forwarder's HTTP
        // client gets the injected latency and faults, which YARP's own client would otherwise never see.
        services.AddSingleton<ContextCircuitBreakers>();
        if (CareBridgeChaos.IsActive(builder.Configuration, builder.Environment))
        {
            services.Replace(ServiceDescriptor.Singleton<IForwarderHttpClientFactory, ChaosForwarderHttpClientFactory>());
        }

        return builder;
    }

    /// <summary>Builds the BFF's request pipeline and endpoints.</summary>
    /// <param name="app">The application.</param>
    /// <returns>The same application.</returns>
    public static WebApplication UseCareBridgeBff(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var options = app.Services.GetRequiredService<IOptions<BffOptions>>().Value;

        app.UseExceptionHandler();
        app.UseStatusCodePages();
        if (!app.Environment.IsDevelopment())
        {
            app.UseHsts();
        }

        app.UseMiddleware<SecurityHeadersMiddleware>(options.Spa.DevServerAddress is null
            ? SecurityHeadersMiddleware.StrictPolicy
            : SecurityHeadersMiddleware.DevServerPolicy);

        var spaFiles = app.UseSpaStaticFiles(options);

        // Routing after the static files: the SPA's 404 fallback for missing files would otherwise match first, and
        // the static files middleware skips requests that already have an endpoint.
        app.UseRouting();

        app.UseMiddleware<RequestSizeLimitMiddleware>(options.MaxRequestBodySize);
        // Before the CSRF check, which recognizes the live hub's WebSocket upgrade through it (#81).
        app.UseWebSockets();
        app.UseMiddleware<CsrfHeaderMiddleware>();
        // The SPA's own endpoints (the dev servers, the index.html fallback) end here: they read no session.
        app.UseSessionlessEndpoints();
        app.UseAuthentication();
        app.UseRateLimiter();
        app.UseAuthorization();

        app.MapDefaultEndpoints();
        app.MapBffEndpoints();
        app.MapDemoSignIn(options.DemoSignIn);
        app.MapBffLiveHub();
        app.MapReverseProxy(proxy =>
            {
                // First, so it sees the final status of every proxied read, including a 401 from the token middleware.
                proxy.UseMiddleware<PatientRecordAccessMiddleware>();
                proxy.UseMiddleware<AccessTokenMiddleware>();
                // Around the forwarding: 503 at once while a context's circuit is open, ProblemDetails for 502 and 504.
                proxy.UseMiddleware<ContextCircuitBreakerMiddleware>();
                proxy.UseSessionAffinity();
                proxy.UseLoadBalancing();
                proxy.UsePassiveHealthChecks();
            })
            .ConfigureEndpoints((endpoint, route) =>
            {
                if (route.Metadata?.ContainsKey(SessionlessEndpoints.RouteMetadata) == true)
                {
                    endpoint.WithoutSession();
                }
            });

        if (spaFiles is not null)
        {
            app.MapSpaFallback(spaFiles);
        }

        return app;
    }
}
