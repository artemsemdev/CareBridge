namespace SampleContext.Api.Infrastructure;

/// <summary>Registers the context's infrastructure: persistence, messaging and projections.</summary>
internal static class InfrastructureServiceCollectionExtensions
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services)
    {
        services.AddSingleton<ExampleItemStore>();
        return services;
    }
}
