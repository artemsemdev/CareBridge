using Microsoft.Extensions.DependencyInjection;

namespace Bff.Tests.Infrastructure;

/// <summary>
/// A class fixture with one <see cref="FakeOidcProvider"/>, one <see cref="EchoApi"/> and one <see cref="BffFactory"/>.
/// Subclasses change the BFF's settings through <see cref="Settings"/> and its services through
/// <see cref="ConfigureServices"/>.
/// </summary>
public class BffHost : IAsyncLifetime
{
    private FakeOidcProvider? _provider;
    private EchoApi? _echo;
    private BffFactory? _factory;

    /// <summary>Gets the identity provider.</summary>
    public FakeOidcProvider Provider => _provider ?? throw new InvalidOperationException("Not started.");

    /// <summary>Gets the downstream API.</summary>
    public EchoApi Echo => _echo ?? throw new InvalidOperationException("Not started.");

    /// <summary>Gets the BFF.</summary>
    public BffFactory Factory => _factory ?? throw new InvalidOperationException("Not started.");

    /// <summary>Gets the configuration overrides of this fixture's BFF.</summary>
    protected virtual IReadOnlyDictionary<string, string?> Settings { get; } = new Dictionary<string, string?>();

    /// <summary>Gets the environment of this fixture's BFF: Production unless a subclass needs another (#92).</summary>
    protected virtual string HostEnvironment => Microsoft.Extensions.Hosting.Environments.Production;

    /// <summary>Changes this fixture's BFF services, after the test defaults.</summary>
    /// <param name="services">The services.</param>
    protected virtual void ConfigureServices(IServiceCollection services)
    {
    }

    /// <inheritdoc />
    public virtual async ValueTask InitializeAsync()
    {
        _provider = await FakeOidcProvider.StartAsync();
        _echo = await EchoApi.StartAsync();
        _factory = new BffFactory(_provider, _echo, Settings, ConfigureServices, HostEnvironment);
        _ = _factory.Server;
    }

    /// <inheritdoc />
    public virtual async ValueTask DisposeAsync()
    {
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }

        if (_echo is not null)
        {
            await _echo.DisposeAsync();
        }

        if (_provider is not null)
        {
            await _provider.DisposeAsync();
        }

        GC.SuppressFinalize(this);
    }
}
