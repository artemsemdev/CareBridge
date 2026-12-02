namespace SampleContext.Api.Features.GetExampleItem;

/// <summary>Validates the route values of <c>GET /api/v1/example-items/{id}</c>.</summary>
internal static class GetExampleItemValidator
{
    public static Dictionary<string, string[]> Validate(Guid id)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

        if (id == Guid.Empty)
        {
            errors["id"] = ["The id must not be empty."];
        }

        return errors;
    }
}
