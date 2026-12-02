using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using RabbitMQ.Client;

namespace CareBridge.Shared.Infrastructure.HealthChecks;

public static class HealthCheckBuilderExtensions
{
    /// <summary>
    /// Adds a SQL Server health check tagged as "ready" so it participates in the /ready probe.
    /// </summary>
    public static IHealthChecksBuilder AddCareBridgeSqlServer(
        this IHealthChecksBuilder builder,
        string connectionString)
    {
        return builder.AddSqlServer(
            connectionString,
            name: "sqlserver",
            failureStatus: HealthStatus.Unhealthy,
            tags: ["ready"]);
    }

    /// <summary>
    /// Adds a RabbitMQ health check tagged as "ready" so it participates in the /ready probe.
    /// </summary>
    public static IHealthChecksBuilder AddCareBridgeRabbitMQ(
        this IHealthChecksBuilder builder,
        string host,
        int port,
        string user,
        string password)
    {
        var connectionFactory = new ConnectionFactory
        {
            HostName = host,
            Port = port,
            UserName = user,
            Password = password
        };
        builder.Services.AddSingleton(_ => new RabbitMqHealthCheckConnection(connectionFactory));

        return builder.AddRabbitMQ(
            sp => sp.GetRequiredService<RabbitMqHealthCheckConnection>().GetConnectionAsync(),
            name: "rabbitmq",
            failureStatus: HealthStatus.Unhealthy,
            tags: ["ready"]);
    }
}
