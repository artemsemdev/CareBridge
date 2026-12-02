using SampleContext.Domain.ExampleItems;

namespace SampleContext.Api.Features.OpenExampleItem;

/// <summary>
/// Validates <see cref="OpenExampleItemRequest"/> before it reaches the domain. Errors are keyed by the
/// JSON property name and returned as an RFC 9457 validation problem. The API building block (#41) may
/// replace this with the built-in Minimal API validation; keep one validator per feature either way.
/// </summary>
internal static class OpenExampleItemValidator
{
    public static Dictionary<string, string[]> Validate(OpenExampleItemRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

        if (string.IsNullOrWhiteSpace(request.Title))
        {
            errors["title"] = ["The title is required."];
        }
        else if (request.Title.Trim().Length > ExampleItem.MaxTitleLength)
        {
            errors["title"] = [$"The title must be at most {ExampleItem.MaxTitleLength} characters."];
        }

        return errors;
    }
}
