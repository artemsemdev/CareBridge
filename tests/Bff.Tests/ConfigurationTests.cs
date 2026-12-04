using CareBridge.Bff;
using CareBridge.Bff.Configuration;
using CareBridge.Bff.Persistence;
using CareBridge.Bff.Proxy;
using CareBridge.Bff.Sessions;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Bff.Tests;

/// <summary>The start-up validation of the BFF settings, the convention-built YARP route table and the URL checks.</summary>
public sealed class ConfigurationTests
{
    [Fact]
    public void ValidOptions_Pass()
    {
        Validate(ValidOptions()).Succeeded.ShouldBeTrue();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not a url")]
    [InlineData("ftp://login.example.test/realms/carebridge")]
    public void AMissingOrInvalidAuthority_Fails(string? authority)
    {
        var options = ValidOptions();
        options.Authority = authority;

        Validate(options).Failed.ShouldBeTrue();
    }

    [Fact]
    public void AnHttpAuthority_NeedsRequireHttpsMetadataOff()
    {
        var options = ValidOptions();
        options.Authority = "http://localhost:8080/realms/carebridge";

        Validate(options).Failed.ShouldBeTrue();

        options.RequireHttpsMetadata = false;
        Validate(options).Succeeded.ShouldBeTrue();
    }

    [Fact]
    public void AMissingClientSecret_Fails_SoThereIsNoUnauthenticatedMode()
    {
        var options = ValidOptions();
        options.ClientSecret = null;

        Validate(options).FailureMessage.ShouldNotBeNull().ShouldContain("Bff:ClientSecret");
    }

    [Theory]
    [InlineData(-1, 10, false)]
    [InlineData(61, 10, false)]
    [InlineData(5, 0, false)]
    [InlineData(0, 1, true)]
    [InlineData(60, 1, true)]
    public void TheAccessAuditWindow_IsAtMostAnHour_AndItsQueueHasRoom(int windowMinutes, int queueCapacity, bool valid)
    {
        var options = ValidOptions();
        options.AccessAudit.Window = TimeSpan.FromMinutes(windowMinutes);
        options.AccessAudit.QueueCapacity = queueCapacity;

        Validate(options).Succeeded.ShouldBe(valid);
    }

    [Fact]
    public void AnIdleTimeoutLongerThanTheAbsoluteLifetime_Fails()
    {
        var options = ValidOptions();
        options.SessionIdleTimeout = TimeSpan.FromHours(9);

        Validate(options).Failed.ShouldBeTrue();
    }

    [Theory]
    [InlineData("CareManagement")]
    [InlineData("care_management")]
    [InlineData("-care")]
    public void AContextNameThatIsNotKebabCase_Fails(string name)
    {
        var options = ValidOptions();
        options.Contexts[name] = new BffContextOptions();

        Validate(options).Failed.ShouldBeTrue();
    }

    [Fact]
    public void Routes_MapEachContextByConvention_ToItsApiPrefix_WithItsAudience()
    {
        var options = ValidOptions();
        options.Contexts["care-management"] = new BffContextOptions();
        options.Contexts["audit"] = new BffContextOptions { Audience = "carebridge-audit-api", Address = "http://audit:8080" };

        var (routes, clusters) = ProxyRoutes.Build(options);

        var careManagement = routes.Single(route => route.RouteId == "context-care-management");
        careManagement.Match.Path.ShouldBe("/api/care-management/{**rest}");
        careManagement.AuthorizationPolicy.ShouldBe("default");
        careManagement.Metadata.ShouldNotBeNull()[ProxyRoutes.AudienceMetadata].ShouldBe("carebridge-care-management");
        careManagement.Transforms.ShouldNotBeNull().ShouldContain(transform => transform.ContainsKey("PathPattern") && transform["PathPattern"] == "/api/{**rest}");
        careManagement.Transforms.ShouldContain(transform => transform.ContainsKey("RequestHeaderRemove") && transform["RequestHeaderRemove"] == "Cookie");
        careManagement.Transforms.ShouldContain(transform =>
            transform.ContainsKey(ContextLocationTransform.Key) && transform[ContextLocationTransform.Key] == "/api/care-management");
        clusters.Single(cluster => cluster.ClusterId == "context-care-management").Destinations!.Single().Value.Address
            .ShouldBe("https+http://care-management");

        routes.Single(route => route.RouteId == "context-audit").Metadata![ProxyRoutes.AudienceMetadata].ShouldBe("carebridge-audit-api");
        clusters.Single(cluster => cluster.ClusterId == "context-audit").Destinations!.Single().Value.Address.ShouldBe("http://audit:8080");
    }

    [Fact]
    public void Routes_HaveNoDevServerRoute_UnlessConfigured()
    {
        var (routes, _) = ProxyRoutes.Build(ValidOptions());

        routes.ShouldBeEmpty();
    }

    [Fact]
    public void TheDevServerRoute_IsAnAnonymousAndSessionlessCatchAll()
    {
        var options = ValidOptions();
        options.Spa.DevServerAddress = "http://localhost:5173";

        var (routes, _) = ProxyRoutes.Build(options);

        routes.ShouldHaveSingleItem().RouteId.ShouldBe("spa-dev-server");
        routes.Single(route => route.RouteId == "spa-dev-server").Match.Path.ShouldBe("/{**rest}");
        routes.ShouldAllBe(route => route.AuthorizationPolicy == "anonymous");
        routes.ShouldAllBe(route => route.Metadata![SessionlessEndpoints.RouteMetadata] == "true");
    }

    [Fact]
    public void ApiRoutes_AreNeverSessionless()
    {
        var options = ValidOptions();
        options.Contexts["care-management"] = new BffContextOptions();
        options.Spa.DevServerAddress = "http://localhost:5173";

        var (routes, _) = ProxyRoutes.Build(options);

        routes.Where(route => route.Match.Path!.StartsWith(BffPaths.Api, StringComparison.Ordinal))
            .ShouldAllBe(route => route.Metadata == null || !route.Metadata.ContainsKey(SessionlessEndpoints.RouteMetadata));
    }

    [Theory]
    [InlineData("/", true)]
    [InlineData("/cases/42?tab=plan#top", true)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("cases", false)]
    [InlineData("//evil.example", false)]
    [InlineData("/\\evil.example", false)]
    [InlineData("https://evil.example", false)]
    [InlineData("/cases\r\nLocation: https://evil.example", false)]
    public void IsLocalUrl_AcceptsOnlyRootRelativePaths(string? url, bool expected)
    {
        BffPaths.IsLocalUrl(url).ShouldBe(expected);
    }

    [Theory]
    [InlineData("bff-db")]
    [InlineData("bff_db")]
    public void TheConnectionPool_IsCapped_WhenTheConnectionStringSetsNoMaximum(string key)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [$"ConnectionStrings:{key}"] = "Host=postgres;Database=bff;Username=bff;" })
            .Build();

        BffConnectionPool.Cap(configuration, BffDbContext.ConnectionName);

        var connectionString = configuration.GetConnectionString(key).ShouldNotBeNull();
        new NpgsqlConnectionStringBuilder(connectionString).MaxPoolSize.ShouldBe(BffConnectionPool.DefaultMaxPoolSize);
        new NpgsqlConnectionStringBuilder(connectionString).Host.ShouldBe("postgres");
    }

    [Theory]
    [InlineData("Maximum Pool Size=50")]
    [InlineData("Max Pool Size=50")]
    [InlineData("maxpoolsize=50")]
    public void TheConnectionPool_KeepsTheConnectionStringsOwnMaximum(string maximum)
    {
        var configured = $"Host=postgres;Database=bff;{maximum}";
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:bff-db"] = configured })
            .Build();

        BffConnectionPool.Cap(configuration, BffDbContext.ConnectionName);

        configuration.GetConnectionString("bff-db").ShouldBe(configured);
    }

    [Fact]
    public void TheConnectionPool_LeavesAMissingConnectionStringMissing()
    {
        var configuration = new ConfigurationBuilder().Build();

        BffConnectionPool.Cap(configuration, BffDbContext.ConnectionName);

        configuration.GetConnectionString("bff-db").ShouldBeNull();
        configuration.GetConnectionString("bff_db").ShouldBeNull();
    }

    private static BffOptions ValidOptions() => new()
    {
        Authority = "https://login.example.test/realms/carebridge",
        ClientSecret = Guid.NewGuid().ToString("N"),
    };

    private static Microsoft.Extensions.Options.ValidateOptionsResult Validate(BffOptions options) =>
        new BffOptionsValidator().Validate(name: null, options);
}
