namespace CareBridge.Bff.Proxy;

/// <summary>
/// The FHIR R4 facade's routes (ADR-022): one browser-facing FHIR base, <see cref="BffPaths.Fhir"/><c>/r4</c>, whose
/// paths are served by different contexts. Each <see cref="FhirRoute"/> names a path under the base and the context that
/// serves it; <see cref="ProxyRoutes.Build"/> turns each into a YARP route to that context, with its audience and circuit
/// breaker, the path forwarded unchanged (every context maps the facade at <c>/fhir/r4</c>). A route whose context is not
/// configured is left out, and an unclaimed <c>/fhir</c> path is a <c>404</c> from the BFF.
/// </summary>
/// <remarks>
/// A context that serves more of the facade adds its rows here. A path belongs to exactly one context, so a FHIR client
/// sees one server, and care-management's CapabilityStatement (<c>metadata</c>) describes the whole base: every exported
/// type (<c>FhirExports</c> in CareBridge.BuildingBlocks.Fhir) has a row here to the context that serves it.
/// </remarks>
internal static class FhirRoutes
{
    /// <summary>The FHIR base the browser calls, <c>/fhir/r4</c>.</summary>
    public const string Base = $"{BffPaths.Fhir}/r4";

    /// <summary>Gets the routes, in the order they are added to the route table.</summary>
    public static IReadOnlyList<FhirRoute> All { get; } =
    [
        // POST [base]: the FHIR transaction interaction, a discharge Bundle (#114).
        new(string.Empty, "care-management"),

        // GET [base]/metadata: the CapabilityStatement.
        new("metadata", "care-management"),

        // POST [base]/Bundle: the same discharge intake under the resource type's name (#114).
        new("Bundle", "care-management"),

        // The read-only export (#115): GET [base]/{Type}/{id} and GET [base]/{Type}?patient:identifier=..., each type to
        // the context that owns its data. The catch-all also matches the type's own path, the search.
        new("CarePlan/{**rest}", "care-management"),
        new("Task/{**rest}", "coordination"),
        new("Observation/{**rest}", "monitoring"),
    ];

    /// <summary>Returns the YARP path template of a route: <see cref="Base"/>, or <see cref="Base"/><c>/{path}</c>.</summary>
    /// <param name="route">The route.</param>
    /// <returns>The path template.</returns>
    public static string PathTemplate(FhirRoute route)
    {
        ArgumentNullException.ThrowIfNull(route);

        return route.Path.Length == 0 ? Base : $"{Base}/{route.Path}";
    }

    /// <summary>Returns the route id: <c>fhir-{context}-{path}</c>, the path in lower case without its catch-all.</summary>
    /// <param name="route">The route.</param>
    /// <returns>The route id.</returns>
    public static string RouteId(FhirRoute route)
    {
        ArgumentNullException.ThrowIfNull(route);

        var path = route.Path.Replace("/{**rest}", string.Empty, StringComparison.Ordinal).Replace('/', '-').ToLowerInvariant();
        return path.Length == 0 ? $"fhir-{route.Context}-base" : $"fhir-{route.Context}-{path}";
    }
}

/// <summary>A path of the FHIR base and the context that serves it.</summary>
/// <param name="Path">The YARP path template under <see cref="FhirRoutes.Base"/>, empty for the base itself.</param>
/// <param name="Context">The context's name, as in <c>Bff:Contexts</c>.</param>
internal sealed record FhirRoute(string Path, string Context);
