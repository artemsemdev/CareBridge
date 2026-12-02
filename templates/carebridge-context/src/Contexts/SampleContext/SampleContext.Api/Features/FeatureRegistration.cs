using SampleContext.Api.Features.GetExampleItem;
using SampleContext.Api.Features.OpenExampleItem;

namespace SampleContext.Api.Features;

/// <summary>
/// The single place where the context's vertical slices are registered. Each feature folder under
/// Features/ holds its endpoint, handler and validator; add one line per feature here.
/// </summary>
internal static class FeatureRegistration
{
    public static IServiceCollection AddFeatures(this IServiceCollection services)
    {
        services.AddScoped<OpenExampleItemHandler>();
        services.AddScoped<GetExampleItemHandler>();
        return services;
    }

    public static IEndpointRouteBuilder MapFeatures(this IEndpointRouteBuilder app)
    {
        var exampleItems = app.MapGroup("/api/v1/example-items").WithTags("ExampleItems");
        exampleItems.MapOpenExampleItem();
        exampleItems.MapGetExampleItem();
        return app;
    }
}
