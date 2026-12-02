using CareBridge.BuildingBlocks.Testing.Categories;
using Testcontainers.RabbitMq;

namespace CareBridge.BuildingBlocks.Testing.Containers;

/// <summary>
/// One RabbitMQ broker in a Testcontainers container, for tests of the v0.6 legacy event bus until the legacy services
/// are cut over (ADR-013). Isolation comes from <b>a unique queue per test</b>; every test shares the broker.
/// </summary>
/// <remarks>
/// <para>
/// The user name is fixed and the password is generated per run and never leaves the process. Pass
/// <see cref="Host"/>, <see cref="Port"/>, <see cref="UserName"/> and <see cref="Password"/> to the code under test
/// as the legacy <c>RabbitMQ:*</c> settings (<see cref="Settings"/>).
/// </para>
/// <para>
/// When Docker is not available and not required (<see cref="DockerAvailability"/>), the container is not started and
/// the <see cref="IntegrationFactAttribute"/> tests that use the fixture are reported as skipped.
/// </para>
/// </remarks>
public class RabbitMqFixture : IAsyncLifetime
{
    /// <summary>The RabbitMQ image, the series the Aspire AppHost runs.</summary>
    public const string DefaultImage = "rabbitmq:4.4-management";

    /// <summary>The broker user.</summary>
    public const string DefaultUserName = "carebridge";

    private readonly RabbitMqContainer _container;
    private bool _started;

    /// <summary>Initializes a new instance of the <see cref="RabbitMqFixture"/> class with <see cref="DefaultImage"/>.</summary>
    public RabbitMqFixture()
        : this(DefaultImage)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="RabbitMqFixture"/> class.</summary>
    /// <param name="image">The RabbitMQ image.</param>
    protected RabbitMqFixture(string image)
    {
        Password = GeneratedSecret.Create("Rb");
        _container = new RabbitMqBuilder(image)
            .WithUsername(DefaultUserName)
            .WithPassword(Password)
            .Build();
    }

    /// <summary>Gets the host name the broker is reachable at.</summary>
    public string Host => Started()._container.Hostname;

    /// <summary>Gets the host port mapped to the broker's AMQP port.</summary>
    public int Port => Started()._container.GetMappedPublicPort(RabbitMqBuilder.RabbitMqPort);

    /// <summary>Gets the broker user name.</summary>
    public string UserName { get; } = DefaultUserName;

    /// <summary>Gets the generated broker password.</summary>
    public string Password { get; }

    /// <summary>
    /// Gets the broker as the v0.6 configuration keys (<c>RabbitMQ:Host</c>, <c>Port</c>, <c>User</c>, <c>Password</c>),
    /// for <c>AddInMemoryCollection</c>.
    /// </summary>
    public IReadOnlyDictionary<string, string?> Settings => new Dictionary<string, string?>
    {
        ["RabbitMQ:Host"] = Host,
        ["RabbitMQ:Port"] = Port.ToString(System.Globalization.CultureInfo.InvariantCulture),
        ["RabbitMQ:User"] = UserName,
        ["RabbitMQ:Password"] = Password,
    };

    /// <inheritdoc />
    public virtual async ValueTask InitializeAsync()
    {
        if (!DockerAvailability.ShouldRun)
        {
            return;
        }

        await _container.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        _started = true;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await DisposeAsyncCore().ConfigureAwait(false);
        GC.SuppressFinalize(this);
    }

    /// <summary>Stops and removes the container.</summary>
    /// <returns>A task that completes when the container is gone.</returns>
    protected virtual async ValueTask DisposeAsyncCore()
    {
        await _container.DisposeAsync().ConfigureAwait(false);
    }

    private RabbitMqFixture Started() =>
        _started
            ? this
            : throw new InvalidOperationException(
                "The RabbitMQ container is not running. Mark Docker-dependent tests with [IntegrationFact] or "
                + "[IntegrationTheory] so they are skipped when Docker is not available. " + DockerAvailability.SkipReason);
}
