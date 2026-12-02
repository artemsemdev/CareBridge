namespace Bff.Tests.Infrastructure;

/// <summary>
/// A class fixture with one <see cref="FakeOidcProvider"/>, one <see cref="EchoApi"/> and one <see cref="BffFactory"/>.
/// Subclasses change the BFF's settings through <see cref="Settings"/>.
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

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        _provider = await FakeOidcProvider.StartAsync();
        _echo = await EchoApi.StartAsync();
        _factory = new BffFactory(_provider, _echo, Settings);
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
