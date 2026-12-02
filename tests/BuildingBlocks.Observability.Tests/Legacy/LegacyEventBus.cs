using System.Diagnostics;
using CareBridge.BuildingBlocks.Testing.Containers;
using CareBridge.BuildingBlocks.Testing.Waiting;
using CareBridge.Shared.Contracts.Events;
using CareBridge.Shared.Infrastructure.Correlation;
using CareBridge.Shared.Infrastructure.Eventing;
using CareBridge.Shared.Infrastructure.Telemetry;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Trace;
using RabbitMQ.Client;

namespace BuildingBlocks.Observability.Tests.Legacy;

/// <summary>
/// A legacy service in miniature: the real <see cref="RabbitMqEventPublisher"/> and
/// <see cref="EventConsumerBackgroundService"/> with ServiceDefaults' OpenTelemetry, as <c>AddCareBridgeDefaults</c>
/// wires them, a handler that records the span it ran in, and the log records the host writes.
/// </summary>
internal sealed class LegacyApp : IAsyncDisposable
{
    public const string TestSourceName = "BuildingBlocks.Observability.Tests";

    private readonly IHost _host;

    private LegacyApp(IHost host, SpanCollection spans, LogCollection logs)
    {
        _host = host;
        Spans = spans;
        Logs = logs;
    }

    public SpanCollection Spans { get; }

    public LogCollection Logs { get; }

    public string CorrelationId { get; } = $"corr-{Guid.NewGuid():N}";

    public IServiceProvider Services => _host.Services;

    public IEventPublisher Publisher => _host.Services.GetRequiredService<IEventPublisher>();

    public RecordingHandler Handler => _host.Services.GetRequiredService<RecordingHandler>();

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    public static async Task<LegacyApp> StartAsync(RabbitMqFixture broker, string queue, Action<EventConsumerOptions>? configure = null)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true, ApplicationName = "legacy-test-service" });
        builder.Configuration.AddInMemoryCollection(broker.Settings);

        var spans = new SpanCollection();
        builder.ConfigureOpenTelemetry();
        builder.Services.ConfigureOpenTelemetryTracerProvider(tracing => tracing
            .AddSource(TestSourceName)
            .AddInMemoryExporter(spans));

        var logs = new LogCollection();
        builder.Logging.AddProvider(logs);

        builder.Services.AddSingleton<CorrelationIdAccessor>();
        builder.Services.AddSingleton<ICorrelationIdAccessor>(sp => sp.GetRequiredService<CorrelationIdAccessor>());
        builder.Services.AddSingleton<MessagingMetrics>();
        builder.Services.AddSingleton<IEventPublisher, RabbitMqEventPublisher>();
        builder.Services.AddSingleton<RecordingHandler>();
        builder.Services.AddScoped<IEventHandler<CaseCreated>>(sp => sp.GetRequiredService<RecordingHandler>());

        var options = new EventConsumerOptions
        {
            QueueName = queue,
            RoutingKeys = [nameof(CaseCreated)],
            EventTypeMap = new Dictionary<string, Type> { [nameof(CaseCreated)] = typeof(CaseCreated) },
        };
        configure?.Invoke(options);
        builder.Services.AddSingleton(options);
        builder.Services.AddHostedService<EventConsumerBackgroundService>();

        // Declare and bind the queue up front, so a message published before the consumer is ready is kept.
        await DeclareQueueAsync(broker, queue);

        var host = builder.Build();
        await host.StartAsync(CancellationToken);

        return new LegacyApp(host, spans, logs);
    }

    /// <summary>Sets the correlation id for the calling flow, as the legacy CorrelationIdMiddleware does per request.</summary>
    public void UseCorrelationId() => _host.Services.GetRequiredService<CorrelationIdAccessor>().Set(CorrelationId);

    public async ValueTask DisposeAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            await _host.StopAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            // Stopping took too long; disposing still releases the host.
        }

        // The publisher is IAsyncDisposable only, so the container must be disposed asynchronously.
        if (_host is IAsyncDisposable disposable)
        {
            await disposable.DisposeAsync();
        }
        else
        {
            _host.Dispose();
        }
    }

    private static async Task DeclareQueueAsync(RabbitMqFixture broker, string queue)
    {
        var factory = new ConnectionFactory { HostName = broker.Host, Port = broker.Port, UserName = broker.UserName, Password = broker.Password };
        await using var connection = await factory.CreateConnectionAsync(CancellationToken);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: CancellationToken);
        await channel.ExchangeDeclareAsync(EventBusTopology.ExchangeName, ExchangeType.Topic, durable: true, cancellationToken: CancellationToken);
        await channel.QueueDeclareAsync(queue, durable: true, exclusive: false, autoDelete: false, cancellationToken: CancellationToken);
        await channel.QueueBindAsync(queue, EventBusTopology.ExchangeName, nameof(CaseCreated), cancellationToken: CancellationToken);
    }
}

/// <summary>One call of <see cref="RecordingHandler.HandleAsync"/>: the case, the span it ran in and whether it threw.</summary>
internal sealed record HandlerCall(Guid CaseId, ActivityContext Span, bool Failed);

/// <summary>Handles <see cref="CaseCreated"/>, records every call with the span it ran in, and fails on request.</summary>
internal sealed class RecordingHandler : IEventHandler<CaseCreated>
{
    private readonly Dictionary<Guid, TaskCompletionSource<ActivityContext>> _handled = [];
    private readonly Dictionary<Guid, string> _failOnce = [];
    private readonly Dictionary<Guid, string> _failAlways = [];
    private readonly List<HandlerCall> _calls = [];

    /// <summary>Gets every call so far, in the order they were made.</summary>
    public IReadOnlyList<HandlerCall> Calls
    {
        get
        {
            lock (_calls)
            {
                return [.. _calls];
            }
        }
    }

    public void FailOnce(Guid caseId, string message)
    {
        lock (_failOnce)
        {
            _failOnce[caseId] = message;
        }
    }

    /// <summary>Makes every attempt to handle the case throw: a poison message.</summary>
    public void FailAlways(Guid caseId, string message)
    {
        lock (_failOnce)
        {
            _failAlways[caseId] = message;
        }
    }

    public IReadOnlyList<HandlerCall> CallsFor(Guid caseId) => [.. Calls.Where(call => call.CaseId == caseId)];

    public Task HandleAsync(CaseCreated @event, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(@event);
        var span = Activity.Current?.Context ?? default;

        string? failure;
        lock (_failOnce)
        {
            if (!_failOnce.Remove(@event.CaseId, out failure))
            {
                _failAlways.TryGetValue(@event.CaseId, out failure);
            }
        }

        lock (_calls)
        {
            _calls.Add(new HandlerCall(@event.CaseId, span, failure is not null));
        }

        if (failure is not null)
        {
            throw new InvalidOperationException(failure);
        }

        Completion(@event.CaseId).TrySetResult(span);
        return Task.CompletedTask;
    }

    public async Task<ActivityContext> WaitForAsync(Guid caseId) =>
        await Completion(caseId).Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

    private TaskCompletionSource<ActivityContext> Completion(Guid caseId)
    {
        lock (_handled)
        {
            if (!_handled.TryGetValue(caseId, out var completion))
            {
                completion = new TaskCompletionSource<ActivityContext>(TaskCreationOptions.RunContinuationsAsynchronously);
                _handled[caseId] = completion;
            }

            return completion;
        }
    }
}

/// <summary>A thread-safe span list for the in-memory exporter, which adds spans as they end.</summary>
internal sealed class SpanCollection : ICollection<Activity>
{
    private readonly List<Activity> _spans = [];

    public int Count
    {
        get
        {
            lock (_spans)
            {
                return _spans.Count;
            }
        }
    }

    public bool IsReadOnly => false;

    public async Task<Activity> WaitForAsync(Func<Activity, bool> predicate) =>
        (await Eventually.ReturnsAsync(
            _ => Task.FromResult(Snapshot().FirstOrDefault(predicate)),
            span => span is not null,
            TimeSpan.FromSeconds(30),
            "the span is exported",
            cancellationToken: TestContext.Current.CancellationToken))!;

    public Activity Single(Func<Activity, bool> predicate) => Snapshot().Single(predicate);

    public IReadOnlyList<Activity> Where(Func<Activity, bool> predicate) => [.. Snapshot().Where(predicate)];

    public void Add(Activity item)
    {
        lock (_spans)
        {
            _spans.Add(item);
        }
    }

    public void Clear()
    {
        lock (_spans)
        {
            _spans.Clear();
        }
    }

    public bool Contains(Activity item) => Snapshot().Contains(item);

    public void CopyTo(Activity[] array, int arrayIndex) => Snapshot().CopyTo(array, arrayIndex);

    public bool Remove(Activity item)
    {
        lock (_spans)
        {
            return _spans.Remove(item);
        }
    }

    public IEnumerator<Activity> GetEnumerator() => Snapshot().GetEnumerator();

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

    private List<Activity> Snapshot()
    {
        lock (_spans)
        {
            return [.. _spans];
        }
    }
}

/// <summary>A log record as the host wrote it: the formatted message, the structured state and the exception.</summary>
internal sealed record CapturedLog(
    string Category,
    LogLevel Level,
    string EventName,
    string Message,
    IReadOnlyDictionary<string, object?> State,
    Exception? Exception);

/// <summary>Captures every log record of a host, for assertions on what is (and is not) logged.</summary>
internal sealed class LogCollection : ILoggerProvider
{
    private readonly List<CapturedLog> _records = [];

    public IReadOnlyList<CapturedLog> Records
    {
        get
        {
            lock (_records)
            {
                return [.. _records];
            }
        }
    }

    public ILogger CreateLogger(string categoryName) => new CapturingLogger(categoryName, this);

    public void Dispose()
    {
    }

    private void Add(CapturedLog record)
    {
        lock (_records)
        {
            _records.Add(record);
        }
    }

    private sealed class CapturingLogger(string category, LogCollection owner) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            ArgumentNullException.ThrowIfNull(formatter);
            var values = state as IEnumerable<KeyValuePair<string, object?>> ?? [];
            owner.Add(new CapturedLog(
                category,
                logLevel,
                eventId.Name ?? string.Empty,
                formatter(state, exception),
                values.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal),
                exception));
        }
    }
}
