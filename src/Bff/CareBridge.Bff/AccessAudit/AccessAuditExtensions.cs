using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CareBridge.Bff.AccessAudit;

/// <summary>The access auditing of case-scoped reads (#85): see <see cref="PatientRecordAccessMiddleware"/>.</summary>
internal static class AccessAuditExtensions
{
    public static IServiceCollection AddBffAccessAudit(this IServiceCollection services)
    {
        services.TryAddSingleton<BffServiceBus>();
        services.TryAddSingleton<AccessAuditMetrics>();
        services.TryAddSingleton<AccessWindow>();
        services.TryAddSingleton<ServiceBusAccessEventPublisher>();
        services.TryAddSingleton<IAccessEventPublisher>(provider => provider.GetRequiredService<ServiceBusAccessEventPublisher>());
        services.AddHostedService(provider => provider.GetRequiredService<ServiceBusAccessEventPublisher>());
        return services;
    }
}
