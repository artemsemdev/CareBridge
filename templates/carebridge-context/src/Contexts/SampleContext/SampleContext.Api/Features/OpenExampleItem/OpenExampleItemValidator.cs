using System.ComponentModel.DataAnnotations;
using SampleContext.Domain.ExampleItems;

namespace SampleContext.Api.Features.OpenExampleItem;

/// <summary>
/// The feature's validation rules beyond the DataAnnotations on <see cref="OpenExampleItemRequest"/>. The built-in
/// Minimal API validation (<c>AddValidation()</c>) runs them before the endpoint and returns failures as an RFC 9457
/// validation problem keyed by JSON property name. A rule that needs I/O (for example a uniqueness check) implements
/// <see cref="IAsyncValidatableObject"/> or an <see cref="AsyncValidationAttribute"/> instead.
/// </summary>
internal sealed partial record OpenExampleItemRequest : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        // Runs only after [Required] passed, so Title is not blank here. The domain trims before it checks the length.
        if (Title is not null && Title.Trim().Length > ExampleItem.MaxTitleLength)
        {
            yield return new ValidationResult(
                $"The title must be at most {ExampleItem.MaxTitleLength} characters.", [nameof(Title)]);
        }
    }
}
